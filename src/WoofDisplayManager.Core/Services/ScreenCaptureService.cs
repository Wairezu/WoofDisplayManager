using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;

namespace WoofDisplayManager.Core.Services;

public sealed record ScreenMonitorInfo(
    int Index,
    string DeviceName,
    int Left,
    int Top,
    int Width,
    int Height,
    bool IsPrimary)
{
    public string DisplayLabel => IsPrimary
        ? $"Monitor {Index} — {Width}×{Height} (Principale)"
        : $"Monitor {Index} — {Width}×{Height}";
}

public sealed record ScreenWindowInfo(
    nint Handle,
    string Title,
    string ProcessName)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(ProcessName)
        ? Title
        : $"{Title} — {ProcessName}";
}

public enum ScreenCaptureStatus
{
    Inactive = 0,
    Ok = 1,
    WindowUnavailable = 2,
    RegionInvalid = 3,
    CaptureError = 4
}

public interface IScreenCaptureService : IDisposable
{
    bool IsCaptureActive { get; }
    bool HasAllocatedBuffers { get; }
    nint SelectedWindowHandle { get; set; }

    IReadOnlyList<ScreenMonitorInfo> EnumerateMonitors();
    IReadOnlyList<ScreenWindowInfo> EnumerateWindows();
    void SetCaptureActive(bool active);
    ScreenCaptureStatus CaptureToCanvas(SKCanvas targetCanvas, int dstWidth, int dstHeight, ScreenCastConfig config);
}

/// <summary>
/// Anti-cheat safe (zero DLL injection), zero-allocation Win32 screen capture service
/// supporting Full Monitor, Single Window (PrintWindow PW_RENDERFULLCONTENT for occluded windows),
/// and Cropped Multi-Monitor Region with optional cursor rendering.
/// Releases 100% of GDI/SkiaSharp capture buffers immediately when Screen Cast is deactivated (0.0% CPU).
/// </summary>
public sealed class ScreenCaptureService : IScreenCaptureService
{
    private const int Srccopy = 0x00CC0020;
    private const int CaptureBlt = 0x40000000;
    private const uint PwRenderFullContent = 0x00000002;
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const uint DwmaCloaked = 14;
    private const uint DwmaExtendedFrameBounds = 9;
    private const uint CursorShowing = 0x00000001;
    private const uint DiNormal = 0x0003;
    private const uint MonitorInfoPrimary = 0x00000001;

    private static readonly SKSamplingOptions LinearSampling = new(SKFilterMode.Linear, SKMipmapMode.None);

    private readonly object _lock = new();
    private readonly SKPaint _blitPaint = new() { IsAntialias = true, BlendMode = SKBlendMode.Src };

    private bool _isActive;
    private bool _disposed;
    private nint _selectedWindowHandle;

    // Reusable GDI 32-bit BGRA top-down DIBSection + zero-copy SKBitmap wrapper (freed on SetCaptureActive(false))
    private IntPtr _memDc;
    private IntPtr _dibBitmap;
    private IntPtr _prevBitmap;
    private IntPtr _dibBits;
    private int _bufW;
    private int _bufH;
    private SKBitmap? _wrappedBitmap;

    // Cached monitor enumeration (refreshed periodically when active or explicitly requested)
    private IReadOnlyList<ScreenMonitorInfo> _cachedMonitors = Array.Empty<ScreenMonitorInfo>();
    private long _lastMonitorRefreshTicks;

    public bool IsCaptureActive
    {
        get
        {
            lock (_lock) return _isActive;
        }
    }

    public bool HasAllocatedBuffers
    {
        get
        {
            lock (_lock) return _dibBitmap != IntPtr.Zero || _wrappedBitmap is not null;
        }
    }

    public nint SelectedWindowHandle
    {
        get
        {
            lock (_lock) return _selectedWindowHandle;
        }
        set
        {
            lock (_lock) _selectedWindowHandle = value;
        }
    }

    public void SetCaptureActive(bool active)
    {
        lock (_lock)
        {
            if (_disposed)
                active = false;

            if (_isActive == active)
                return;

            _isActive = active;
            if (!active)
            {
                ReleaseCaptureBuffersLocked();
            }
        }
    }

    public IReadOnlyList<ScreenMonitorInfo> EnumerateMonitors()
    {
        if (!OperatingSystem.IsWindows())
            return Array.Empty<ScreenMonitorInfo>();

        var list = new List<ScreenMonitorInfo>();
        try
        {
            int idx = 0;
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref Rect lprc, IntPtr data) =>
            {
                var info = new MonitorInfoEx { CbSize = (uint)Marshal.SizeOf<MonitorInfoEx>() };
                if (GetMonitorInfo(hMon, ref info))
                {
                    idx++;
                    int w = info.RcMonitor.Right - info.RcMonitor.Left;
                    int h = info.RcMonitor.Bottom - info.RcMonitor.Top;
                    bool primary = (info.DwFlags & MonitorInfoPrimary) != 0;
                    string dev = info.SzDevice?.TrimEnd('\0') ?? $"DISPLAY{idx}";
                    if (w > 0 && h > 0)
                    {
                        list.Add(new ScreenMonitorInfo(idx, dev, info.RcMonitor.Left, info.RcMonitor.Top, w, h, primary));
                    }
                }
                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            // Ignore transient display topology errors
        }

        // Put primary monitor first while keeping clean sequential 1..N index
        var ordered = list
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.Left)
            .ThenBy(m => m.Top)
            .Select((m, i) => m with { Index = i + 1 })
            .ToArray();

        lock (_lock)
        {
            _cachedMonitors = ordered;
            _lastMonitorRefreshTicks = Environment.TickCount64;
        }

        return ordered;
    }

    public IReadOnlyList<ScreenWindowInfo> EnumerateWindows()
    {
        if (!OperatingSystem.IsWindows())
            return Array.Empty<ScreenWindowInfo>();

        int selfPid = Environment.ProcessId;
        var results = new List<ScreenWindowInfo>();
        var titleBuf = new StringBuilder(256);

        try
        {
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd))
                    return true;

                int exStyle = GetWindowLong(hwnd, GwlExStyle);
                if ((exStyle & WsExToolWindow) != 0)
                    return true;

                // Skip cloaked UWP/background Windows 11 system frames
                if (DwmGetWindowAttribute(hwnd, DwmaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;

                int len = GetWindowTextLength(hwnd);
                if (len <= 0)
                    return true;

                titleBuf.Clear();
                if (titleBuf.Capacity < len + 1)
                    titleBuf.EnsureCapacity(len + 1);
                if (GetWindowText(hwnd, titleBuf, titleBuf.Capacity) <= 0)
                    return true;

                string title = titleBuf.ToString().Trim();
                if (string.IsNullOrWhiteSpace(title)
                    || title.Equals("Program Manager", StringComparison.OrdinalIgnoreCase)
                    || title.Equals("Windows Input Experience", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid == 0 || (int)pid == selfPid)
                    return true;

                if (!GetWindowRect(hwnd, out var rect))
                    return true;
                if (rect.Right - rect.Left < 40 || rect.Bottom - rect.Top < 40)
                    return true;

                string procName = string.Empty;
                try
                {
                    using var p = Process.GetProcessById((int)pid);
                    procName = p.ProcessName;
                }
                catch { /* process exited or inaccessible */ }

                if (procName.Equals("TextInputHost", StringComparison.OrdinalIgnoreCase)
                    || procName.Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                results.Add(new ScreenWindowInfo(hwnd, title, procName));
                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            // Ignore enumeration errors
        }

        return results.OrderBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public ScreenCaptureStatus CaptureToCanvas(SKCanvas targetCanvas, int dstWidth, int dstHeight, ScreenCastConfig config)
    {
        if (!OperatingSystem.IsWindows())
            return ScreenCaptureStatus.Inactive;

        lock (_lock)
        {
            if (_disposed || !_isActive)
                return ScreenCaptureStatus.Inactive;

            return config.SourceKind switch
            {
                ScreenCastSourceKind.Window => CaptureWindowLocked(targetCanvas, dstWidth, dstHeight, config),
                ScreenCastSourceKind.Region => CaptureRegionLocked(targetCanvas, dstWidth, dstHeight, config),
                _ => CaptureMonitorLocked(targetCanvas, dstWidth, dstHeight, config)
            };
        }
    }

    private ScreenCaptureStatus CaptureMonitorLocked(SKCanvas targetCanvas, int dstWidth, int dstHeight, ScreenCastConfig config)
    {
        if (_cachedMonitors.Count == 0 || Environment.TickCount64 - _lastMonitorRefreshTicks > 10000)
        {
            // Refresh outside nested lock by reading current list inline
            var refreshed = EnumerateMonitorsUnlocked();
            _cachedMonitors = refreshed;
            _lastMonitorRefreshTicks = Environment.TickCount64;
        }

        ScreenMonitorInfo? mon = !string.IsNullOrWhiteSpace(config.MonitorDeviceName)
            ? _cachedMonitors.FirstOrDefault(m => m.DeviceName.Equals(config.MonitorDeviceName, StringComparison.OrdinalIgnoreCase))
            : null;
        mon ??= _cachedMonitors.FirstOrDefault(m => m.IsPrimary) ?? _cachedMonitors.FirstOrDefault();

        if (mon is null || mon.Width <= 0 || mon.Height <= 0)
            return ScreenCaptureStatus.CaptureError;

        return CaptureDesktopRectLocked(
            targetCanvas, dstWidth, dstHeight,
            mon.Left, mon.Top, mon.Width, mon.Height,
            config.FitMode, config.ShowCursor);
    }

    private ScreenCaptureStatus CaptureRegionLocked(SKCanvas targetCanvas, int dstWidth, int dstHeight, ScreenCastConfig config)
    {
        if (config.RegionWidth < 16 || config.RegionHeight < 16)
            return ScreenCaptureStatus.RegionInvalid;

        return CaptureDesktopRectLocked(
            targetCanvas, dstWidth, dstHeight,
            config.RegionX, config.RegionY, config.RegionWidth, config.RegionHeight,
            config.FitMode, config.ShowCursor);
    }

    private ScreenCaptureStatus CaptureDesktopRectLocked(
        SKCanvas targetCanvas, int dstWidth, int dstHeight,
        int srcX, int srcY, int srcW, int srcH,
        ScreenCastFitMode fitMode, bool showCursor)
    {
        if (!EnsureCaptureBufferLocked(srcW, srcH))
            return ScreenCaptureStatus.CaptureError;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            return ScreenCaptureStatus.CaptureError;

        try
        {
            if (!BitBlt(_memDc, 0, 0, srcW, srcH, screenDc, srcX, srcY, Srccopy | CaptureBlt))
                return ScreenCaptureStatus.CaptureError;

            if (showCursor)
                DrawCursorOntoDc(_memDc, srcX, srcY);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }

        BlitWrappedBitmapToCanvas(targetCanvas, dstWidth, dstHeight, fitMode);
        return ScreenCaptureStatus.Ok;
    }

    private ScreenCaptureStatus CaptureWindowLocked(SKCanvas targetCanvas, int dstWidth, int dstHeight, ScreenCastConfig config)
    {
        nint hwnd = _selectedWindowHandle;

        // If user persisted a window hint across restart and handle is unset/invalid, try to re-resolve once
        if ((hwnd == 0 || !IsWindow(hwnd)) && !string.IsNullOrWhiteSpace(config.WindowTitleHint))
        {
            hwnd = TryResolveWindowHandleByHint(config.WindowTitleHint, config.WindowProcessHint);
            _selectedWindowHandle = hwnd;
        }

        if (hwnd == 0 || !IsWindow(hwnd) || IsIconic(hwnd) || !IsWindowVisible(hwnd))
            return ScreenCaptureStatus.WindowUnavailable;

        if (!GetWindowRect(hwnd, out var winRect))
            return ScreenCaptureStatus.WindowUnavailable;

        int winW = winRect.Right - winRect.Left;
        int winH = winRect.Bottom - winRect.Top;
        if (winW < 16 || winH < 16)
            return ScreenCaptureStatus.WindowUnavailable;

        if (!EnsureCaptureBufferLocked(winW, winH))
            return ScreenCaptureStatus.CaptureError;

        // PrintWindow with PW_RENDERFULLCONTENT (0x2) captures DirectX/DWM/browser windows cleanly even when partially covered
        bool captured = PrintWindow(hwnd, _memDc, PwRenderFullContent);
        if (!captured)
        {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc != IntPtr.Zero)
            {
                try
                {
                    captured = BitBlt(_memDc, 0, 0, winW, winH, screenDc, winRect.Left, winRect.Top, Srccopy | CaptureBlt);
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
        }

        if (!captured)
            return ScreenCaptureStatus.CaptureError;

        if (config.ShowCursor)
            DrawCursorOntoDc(_memDc, winRect.Left, winRect.Top);

        // Trim Windows 11 invisible drop-shadow margin if DWM extended frame bounds are tighter than GetWindowRect
        int cropLeft = 0, cropTop = 0, cropW = winW, cropH = winH;
        if (DwmGetWindowAttribute(hwnd, DwmaExtendedFrameBounds, out Rect extRect, Marshal.SizeOf<Rect>()) == 0)
        {
            int cl = Math.Clamp(extRect.Left - winRect.Left, 0, winW - 1);
            int ct = Math.Clamp(extRect.Top - winRect.Top, 0, winH - 1);
            int cr = Math.Clamp(extRect.Right - winRect.Left, cl + 1, winW);
            int cb = Math.Clamp(extRect.Bottom - winRect.Top, ct + 1, winH);
            if (cr - cl >= 16 && cb - ct >= 16)
            {
                cropLeft = cl;
                cropTop = ct;
                cropW = cr - cl;
                cropH = cb - ct;
            }
        }

        BlitWrappedBitmapToCanvas(targetCanvas, dstWidth, dstHeight, config.FitMode, cropLeft, cropTop, cropW, cropH);
        return ScreenCaptureStatus.Ok;
    }

    private void BlitWrappedBitmapToCanvas(
        SKCanvas targetCanvas, int dstWidth, int dstHeight, ScreenCastFitMode fitMode,
        int subX = 0, int subY = 0, int subW = 0, int subH = 0)
    {
        if (_wrappedBitmap is null)
            return;

        int effW = subW > 0 ? subW : _bufW;
        int effH = subH > 0 ? subH : _bufH;
        var fit = ScreenCastGeometry.ComputeFitRects(effW, effH, dstWidth, dstHeight, fitMode);
        if (fit.DestRect.IsEmpty || fit.SourceRect.IsEmpty)
            return;

        var srcRect = new SKRect(
            fit.SourceRect.Left + subX,
            fit.SourceRect.Top + subY,
            fit.SourceRect.Right + subX,
            fit.SourceRect.Bottom + subY);

        using var img = SKImage.FromPixels(_wrappedBitmap.PeekPixels());
        if (img is not null)
        {
            targetCanvas.DrawImage(img, srcRect, fit.DestRect, LinearSampling, _blitPaint);
        }
    }

    private bool EnsureCaptureBufferLocked(int width, int height)
    {
        if (_memDc != IntPtr.Zero && _dibBitmap != IntPtr.Zero && _wrappedBitmap is not null
            && _bufW == width && _bufH == height)
        {
            return true;
        }

        ReleaseCaptureBuffersLocked();

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            return false;

        try
        {
            _memDc = CreateCompatibleDC(screenDc);
            if (_memDc == IntPtr.Zero)
                return false;

            var bmi = new BitmapInfo
            {
                BmiHeader = new BitmapInfoHeader
                {
                    BiSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                    BiWidth = width,
                    BiHeight = -height, // Negative = top-down BGRA matching SKColorType.Bgra8888
                    BiPlanes = 1,
                    BiBitCount = 32,
                    BiCompression = 0 // BI_RGB
                }
            };

            _dibBitmap = CreateDIBSection(_memDc, ref bmi, 0, out _dibBits, IntPtr.Zero, 0);
            if (_dibBitmap == IntPtr.Zero || _dibBits == IntPtr.Zero)
            {
                ReleaseCaptureBuffersLocked();
                return false;
            }

            _prevBitmap = SelectObject(_memDc, _dibBitmap);
            _bufW = width;
            _bufH = height;

            var skInfo = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var bmp = new SKBitmap();
            if (!bmp.InstallPixels(skInfo, _dibBits, width * 4))
            {
                bmp.Dispose();
                ReleaseCaptureBuffersLocked();
                return false;
            }

            _wrappedBitmap = bmp;
            return true;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private void ReleaseCaptureBuffersLocked()
    {
        try { _wrappedBitmap?.Dispose(); } catch { /* ignore */ }
        _wrappedBitmap = null;

        if (_memDc != IntPtr.Zero)
        {
            if (_prevBitmap != IntPtr.Zero)
            {
                SelectObject(_memDc, _prevBitmap);
                _prevBitmap = IntPtr.Zero;
            }
            if (_dibBitmap != IntPtr.Zero)
            {
                DeleteObject(_dibBitmap);
                _dibBitmap = IntPtr.Zero;
            }
            DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }

        _dibBits = IntPtr.Zero;
        _bufW = 0;
        _bufH = 0;
    }

    private static void DrawCursorOntoDc(IntPtr targetDc, int originX, int originY)
    {
        var ci = new CursorInfo { CbSize = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref ci) || (ci.Flags & CursorShowing) == 0 || ci.HCursor == IntPtr.Zero)
            return;

        int drawX = ci.PtScreenPos.X - originX;
        int drawY = ci.PtScreenPos.Y - originY;

        if (GetIconInfo(ci.HCursor, out var iconInfo))
        {
            try
            {
                drawX -= iconInfo.XHotspot;
                drawY -= iconInfo.YHotspot;
            }
            finally
            {
                if (iconInfo.HbmMask != IntPtr.Zero) DeleteObject(iconInfo.HbmMask);
                if (iconInfo.HbmColor != IntPtr.Zero) DeleteObject(iconInfo.HbmColor);
            }
        }

        DrawIconEx(targetDc, drawX, drawY, ci.HCursor, 0, 0, 0, IntPtr.Zero, DiNormal);
    }

    private IReadOnlyList<ScreenMonitorInfo> EnumerateMonitorsUnlocked()
    {
        var list = new List<ScreenMonitorInfo>();
        try
        {
            int idx = 0;
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref Rect lprc, IntPtr data) =>
            {
                var info = new MonitorInfoEx { CbSize = (uint)Marshal.SizeOf<MonitorInfoEx>() };
                if (GetMonitorInfo(hMon, ref info))
                {
                    idx++;
                    int w = info.RcMonitor.Right - info.RcMonitor.Left;
                    int h = info.RcMonitor.Bottom - info.RcMonitor.Top;
                    bool primary = (info.DwFlags & MonitorInfoPrimary) != 0;
                    string dev = info.SzDevice?.TrimEnd('\0') ?? $"DISPLAY{idx}";
                    if (w > 0 && h > 0)
                        list.Add(new ScreenMonitorInfo(idx, dev, info.RcMonitor.Left, info.RcMonitor.Top, w, h, primary));
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { /* ignore */ }

        return list
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.Left)
            .ThenBy(m => m.Top)
            .Select((m, i) => m with { Index = i + 1 })
            .ToArray();
    }

    private nint TryResolveWindowHandleByHint(string titleHint, string processHint)
    {
        var windows = EnumerateWindows();
        var exact = windows.FirstOrDefault(w =>
            w.Title.Equals(titleHint, StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(processHint) || w.ProcessName.Equals(processHint, StringComparison.OrdinalIgnoreCase)));
        if (exact is not null)
            return exact.Handle;

        var byProc = !string.IsNullOrWhiteSpace(processHint)
            ? windows.FirstOrDefault(w => w.ProcessName.Equals(processHint, StringComparison.OrdinalIgnoreCase))
            : null;
        return byProc?.Handle ?? 0;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            _disposed = true;
            _isActive = false;
            ReleaseCaptureBuffersLocked();
        }
        _blitPaint.Dispose();
    }

    #region Win32 Interop

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref Rect lprcMonitor, IntPtr dwData);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public uint CbSize;
        public Rect RcMonitor;
        public Rect RcWork;
        public uint DwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string SzDevice;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint BiSize;
        public int BiWidth;
        public int BiHeight;
        public ushort BiPlanes;
        public ushort BiBitCount;
        public uint BiCompression;
        public uint BiSizeImage;
        public int BiXPelsPerMeter;
        public int BiYPelsPerMeter;
        public uint BiClrUsed;
        public uint BiClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader BmiHeader;
        public uint BmiColors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int CbSize;
        public uint Flags;
        public IntPtr HCursor;
        public Point PtScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)] public bool FIcon;
        public int XHotspot;
        public int YHotspot;
        public IntPtr HbmMask;
        public IntPtr HbmColor;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoEx lpmi);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, uint dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, uint dwAttribute, out Rect pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfo pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest, IntPtr hdcSrc, int xSrc, int ySrc, int rop);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorInfo(ref CursorInfo pci);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(IntPtr hIcon, out IconInfo piconinfo);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyHeight, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);

    #endregion
}
