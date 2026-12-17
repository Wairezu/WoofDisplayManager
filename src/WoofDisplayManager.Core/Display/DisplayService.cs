using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.Core.Display;

/// <summary>
/// Manages the LCD rendering loop, adaptive frame rate (1 FPS static / configurable 15-20 FPS GIF),
/// automatic USB 0402:3922 reconnection, Sleep/Resume handling, and zero-allocation buffer reuse.
/// Preview callbacks are skipped entirely when the main window is hidden in the System Tray.
/// </summary>
public sealed class DisplayService : IDisposable
{
    private static readonly TimeSpan ReconnectInterval = TimeSpan.FromSeconds(3);

    private readonly ConfigService _configService;
    private readonly Func<DisplayMode> _effectiveModeResolver;
    private readonly IFrameRenderer _renderer;
    private readonly SKBitmap _frameBitmap;
    private readonly SKCanvas _frameCanvas;
    private readonly byte[] _rgb565Buffer = new byte[ScsiProtocol.FrameByteSize];
    private readonly byte[] _previewBgraBuffer = new byte[ScsiProtocol.DisplayWidth * ScsiProtocol.DisplayHeight * 4];
    private readonly object _transportLock = new();

    private IDisplayTransport? _transport;
    private bool _transportIsMock;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private volatile bool _isPreviewActive;
    private volatile bool _isSuspended;
    private volatile bool _forceRefresh;
    private bool _disposed;

    public DisplayDeviceInfo DeviceInfo { get; private set; } = DisplayDeviceInfo.Disconnected();
    public DisplayMode ActiveDisplayMode { get; private set; } = DisplayMode.GamingResources;
    public double CurrentFps { get; private set; }

    /// <summary>
    /// Controls whether the BGRA preview buffer is copied and dispatched to the UI.
    /// Set to false when the main window is minimized to the System Tray to save CPU/RAM.
    /// </summary>
    public bool IsPreviewActive
    {
        get => _isPreviewActive;
        set
        {
            _isPreviewActive = value;
            if (value)
                _forceRefresh = true;
        }
    }

    /// <summary>
    /// Raised ONLY when <see cref="IsPreviewActive"/> is true. Passes a reusable 320x240 BGRA8888 buffer.
    /// Subscribers must consume/copy the buffer synchronously inside the handler.
    /// </summary>
    public event Action<byte[], int, int>? PreviewFrameReady;
    public event EventHandler<DisplayDeviceInfo>? DeviceInfoChanged;
    public event EventHandler<DisplayMode>? ActiveModeChanged;

    public DisplayService(
        ConfigService configService,
        IFrameRenderer renderer,
        Func<DisplayMode>? effectiveModeResolver = null)
    {
        _configService = configService;
        _renderer = renderer;
        _effectiveModeResolver = effectiveModeResolver ?? (() => _configService.Current.Display.ManualMode);

        var imageInfo = new SKImageInfo(
            ScsiProtocol.DisplayWidth,
            ScsiProtocol.DisplayHeight,
            SKColorType.Bgra8888,
            SKAlphaType.Premul);

        _frameBitmap = new SKBitmap(imageInfo);
        _frameCanvas = new SKCanvas(_frameBitmap);
        _configService.ConfigChanged += (_, _) => _forceRefresh = true;
    }

    public void Start()
    {
        if (_loopTask is not null)
            return;

        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token), _cts.Token);
    }

    public void RequestImmediateRefresh() => _forceRefresh = true;

    public void HandleSystemSuspend()
    {
        _isSuspended = true;
        lock (_transportLock)
        {
            if (_configService.Current.General.ClearDisplayOnSleep && _transport is { IsConnected: true })
            {
                try { _transport.Clear(); } catch { /* ignore on suspend */ }
            }

            _transport?.Disconnect();
        }

        UpdateDeviceInfo(new DisplayDeviceInfo(
            DisplayConnectionState.Suspended,
            DeviceInfo.DevicePath,
            DeviceInfo.FblCode,
            DeviceInfo.DetectedBigEndian,
            DeviceInfo.IsMock,
            "Sistema in sospensione..."));
    }

    public void HandleSystemResume()
    {
        _isSuspended = false;
        _forceRefresh = true;
    }

    public async Task StopAsync()
    {
        if (_cts is null)
            return;

        _cts.Cancel();
        if (_loopTask is not null)
        {
            try { await _loopTask.ConfigureAwait(false); } catch { /* expected */ }
        }

        lock (_transportLock)
        {
            if (_configService.Current.General.ClearDisplayOnExit && _transport is { IsConnected: true })
            {
                try { _transport.Clear(); } catch { /* ignore */ }
            }

            _transport?.Dispose();
            _transport = null;
        }

        _cts.Dispose();
        _cts = null;
        _loopTask = null;
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        DateTime lastReconnectAttempt = DateTime.MinValue;
        long frameCounter = 0;
        var fpsWindowStart = stopwatch.Elapsed;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (_isSuspended)
                {
                    await Task.Delay(500, ct).ConfigureAwait(false);
                    continue;
                }

                var config = _configService.Current;
                EnsureTransportMatchesConfig(config.Display.UseMockDisplay);

                IDisplayTransport? transport;
                lock (_transportLock)
                {
                    transport = _transport;
                }

                if (transport is not null && !transport.IsConnected)
                {
                    if (DateTime.UtcNow - lastReconnectAttempt >= ReconnectInterval)
                    {
                        lastReconnectAttempt = DateTime.UtcNow;
                        await transport.ConnectAsync(ct).ConfigureAwait(false);
                        UpdateDeviceInfo(transport.DeviceInfo);
                    }
                }

                bool hasConnectedHardware = transport is { IsConnected: true };
                bool shouldRender = hasConnectedHardware || _isPreviewActive;

                bool animated = false;
                if (shouldRender)
                {
                    var mode = _effectiveModeResolver();
                    if (mode != ActiveDisplayMode)
                    {
                        ActiveDisplayMode = mode;
                        ActiveModeChanged?.Invoke(this, mode);
                    }

                    animated = RenderWithRotation(config, mode, stopwatch.Elapsed);

                    int bgraLength = _previewBgraBuffer.Length;
                    IntPtr pixelsPtr = _frameBitmap.GetPixels();

                    if (hasConnectedHardware && transport is not null)
                    {
                        bool useBigEndian = transport.DeviceInfo.DetectedBigEndian ^ config.Display.InvertRgb565ByteOrder;
                        float brightness = config.Display.BrightnessPercent / 100f;
                        ConvertBitmapToRgb565(pixelsPtr, bgraLength, _rgb565Buffer, useBigEndian, brightness);

                        if (!transport.SendFrameRgb565(_rgb565Buffer))
                        {
                            UpdateDeviceInfo(transport.DeviceInfo);
                        }
                    }

                    if (_isPreviewActive && PreviewFrameReady is not null)
                    {
                        Marshal.Copy(pixelsPtr, _previewBgraBuffer, 0, bgraLength);
                        ApplyBrightnessPreviewInPlace(_previewBgraBuffer, config.Display.BrightnessPercent);
                        PreviewFrameReady.Invoke(_previewBgraBuffer, ScsiProtocol.DisplayWidth, ScsiProtocol.DisplayHeight);
                    }

                    frameCounter++;
                    var fpsElapsed = (stopwatch.Elapsed - fpsWindowStart).TotalSeconds;
                    if (fpsElapsed >= 2.0)
                    {
                        CurrentFps = frameCounter / fpsElapsed;
                        frameCounter = 0;
                        fpsWindowStart = stopwatch.Elapsed;
                    }
                }

                _forceRefresh = false;

                int targetDelayMs = animated
                    ? Math.Clamp(1000 / Math.Clamp(config.Display.GifFps, 1, 25), 40, 1000)
                    : 1000;

                // Wake up early if settings changed or preview was re-enabled
                int waited = 0;
                const int sliceMs = 50;
                while (waited < targetDelayMs && !_forceRefresh && !ct.IsCancellationRequested)
                {
                    int step = Math.Min(sliceMs, targetDelayMs - waited);
                    await Task.Delay(step, ct).ConfigureAwait(false);
                    waited += step;
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(1000, ct).ConfigureAwait(false);
            }
        }
    }

    private bool RenderWithRotation(AppConfig config, DisplayMode mode, TimeSpan elapsed)
    {
        _frameCanvas.Save();
        try
        {
            _frameCanvas.Clear(SKColors.Black);

            int logicalW = ScsiProtocol.DisplayWidth;
            int logicalH = ScsiProtocol.DisplayHeight;

            switch (config.Display.Rotation)
            {
                case DisplayRotation.Rotate90:
                    _frameCanvas.Translate(ScsiProtocol.DisplayWidth, 0);
                    _frameCanvas.RotateDegrees(90);
                    logicalW = ScsiProtocol.DisplayHeight;
                    logicalH = ScsiProtocol.DisplayWidth;
                    break;
                case DisplayRotation.Rotate180:
                    _frameCanvas.Translate(ScsiProtocol.DisplayWidth, ScsiProtocol.DisplayHeight);
                    _frameCanvas.RotateDegrees(180);
                    break;
                case DisplayRotation.Rotate270:
                    _frameCanvas.Translate(0, ScsiProtocol.DisplayHeight);
                    _frameCanvas.RotateDegrees(270);
                    logicalW = ScsiProtocol.DisplayHeight;
                    logicalH = ScsiProtocol.DisplayWidth;
                    break;
            }

            return _renderer.RenderFrame(_frameCanvas, logicalW, logicalH, config, mode, elapsed);
        }
        finally
        {
            _frameCanvas.Restore();
        }
    }

    private static unsafe void ConvertBitmapToRgb565(
        IntPtr pixelsPtr,
        int bgraLength,
        byte[] rgb565Buffer,
        bool useBigEndian,
        float brightness)
    {
        var bgraSpan = new ReadOnlySpan<byte>((void*)pixelsPtr, bgraLength);
        ScsiProtocol.ConvertBgra8888ToRgb565(bgraSpan, rgb565Buffer, useBigEndian, brightness);
    }

    private static void ApplyBrightnessPreviewInPlace(byte[] bgra, int brightnessPercent)
    {
        if (brightnessPercent >= 100)
            return;

        int scale = (int)Math.Round(Math.Clamp(brightnessPercent, 0, 100) / 100f * 256f);
        if (scale <= 0)
        {
            for (int i = 0; i < bgra.Length; i += 4)
            {
                bgra[i] = 0;
                bgra[i + 1] = 0;
                bgra[i + 2] = 0;
                bgra[i + 3] = 255;
            }
            return;
        }

        for (int i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = (byte)((bgra[i] * scale) >> 8);
            bgra[i + 1] = (byte)((bgra[i + 1] * scale) >> 8);
            bgra[i + 2] = (byte)((bgra[i + 2] * scale) >> 8);
        }
    }

    private void EnsureTransportMatchesConfig(bool useMock)
    {
        lock (_transportLock)
        {
            if (_transport is not null && _transportIsMock == useMock)
                return;

            _transport?.Dispose();
            _transportIsMock = useMock;

            if (useMock || !OperatingSystem.IsWindows())
            {
                _transport = new MockDisplayTransport();
            }
            else
            {
                _transport = new ThermalrightScsiDisplay();
            }

            UpdateDeviceInfo(_transport.DeviceInfo);
        }
    }

    private void UpdateDeviceInfo(DisplayDeviceInfo info)
    {
        if (info == DeviceInfo)
            return;

        DeviceInfo = info;
        DeviceInfoChanged?.Invoke(this, info);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        try { StopAsync().GetAwaiter().GetResult(); } catch { /* ignore */ }
        _frameCanvas.Dispose();
        _frameBitmap.Dispose();
    }
}
