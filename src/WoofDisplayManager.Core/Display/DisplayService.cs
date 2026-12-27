using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.Core.Display;

/// <summary>
/// Manages the LCD rendering loop, two-stage upright-compose -> hardware-wire rotation pipeline
/// (supporting 240x320 portrait GRAM on 0402:3922 FBL 0x32/0x33 and 320x240 landscape GRAM),
/// atomic 3-chunk SCSI serialization, adaptive frame rate, auto-reconnection, and tray preview pause.
/// </summary>
public sealed class DisplayService : IDisposable
{
    private static readonly TimeSpan ReconnectInterval = TimeSpan.FromSeconds(3);

    private readonly ConfigService _configService;
    private readonly Func<DisplayMode> _effectiveModeResolver;
    private readonly IFrameRenderer _renderer;
    private readonly Func<bool>? _isMusicPlayingProvider;
    private readonly Action<bool>? _onAudioCaptureActiveChanged;
    private readonly Action<bool>? _onScreenCaptureActiveChanged;

    // Reusable Opaque BGRA8888 surfaces (zero per-frame heap allocations, no premultiplied alpha artifacts)
    private readonly SKBitmap _composeLandscape;
    private readonly SKCanvas _composeLandscapeCanvas;
    private readonly SKBitmap _composePortrait;
    private readonly SKCanvas _composePortraitCanvas;
    private readonly SKBitmap _wirePortrait;
    private readonly SKCanvas _wirePortraitCanvas;
    private readonly SKBitmap _wireLandscape;
    private readonly SKCanvas _wireLandscapeCanvas;

    private readonly SKPaint _srcClearPaint = new() { Color = SKColors.Black, BlendMode = SKBlendMode.Src, Style = SKPaintStyle.Fill };
    private readonly byte[] _rgb565Buffer = new byte[ScsiProtocol.FrameByteSize];
    private readonly byte[] _previewBgraBuffer = new byte[ScsiProtocol.DisplayWidth * ScsiProtocol.DisplayHeight * 4];
    private readonly object _transportLock = new();
    private readonly SemaphoreSlim _frameIoGate = new(1, 1);
    private readonly SemaphoreSlim _refreshWakeup = new(0, 1);

    private IDisplayTransport? _transport;
    private bool _transportIsMock;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private volatile bool _isPreviewActive;
    private volatile bool _isSuspended;
    private volatile bool _forceRefresh;
    private bool _lastAudioCaptureActive;
    private bool _lastScreenCaptureActive;
    private long _testPatternUntilUtcTicks;
    private bool _disposed;

    public DisplayDeviceInfo DeviceInfo { get; private set; } = DisplayDeviceInfo.Disconnected();
    public DisplayMode ActiveDisplayMode { get; private set; } = DisplayMode.GamingResources;
    public double CurrentFps { get; private set; }
    public bool IsTestPatternActive => DateTime.UtcNow.Ticks < Interlocked.Read(ref _testPatternUntilUtcTicks);

    /// <summary>
    /// Controls whether the upright BGRA preview buffer is copied and dispatched to the UI.
    /// Set to false when the main window is minimized to the System Tray to save CPU/RAM.
    /// </summary>
    public bool IsPreviewActive
    {
        get => _isPreviewActive;
        set
        {
            _isPreviewActive = value;
            if (value)
                SignalWakeup();
        }
    }

    /// <summary>
    /// Raised ONLY when <see cref="IsPreviewActive"/> is true. Passes a reusable upright BGRA8888 buffer
    /// along with its compose dimensions (320x240 for 0°/180°, 240x320 for 90°/270°).
    /// </summary>
    public event Action<byte[], int, int>? PreviewFrameReady;
    public event EventHandler<DisplayDeviceInfo>? DeviceInfoChanged;
    public event EventHandler<DisplayMode>? ActiveModeChanged;

    public DisplayService(
        ConfigService configService,
        IFrameRenderer renderer,
        Func<DisplayMode>? effectiveModeResolver = null,
        Func<bool>? isMusicPlayingProvider = null,
        Action<bool>? onAudioCaptureActiveChanged = null,
        Action<bool>? onScreenCaptureActiveChanged = null)
    {
        _configService = configService;
        _renderer = renderer;
        _effectiveModeResolver = effectiveModeResolver ?? (() => _configService.Current.Display.ManualMode);
        _isMusicPlayingProvider = isMusicPlayingProvider;
        _onAudioCaptureActiveChanged = onAudioCaptureActiveChanged;
        _onScreenCaptureActiveChanged = onScreenCaptureActiveChanged;

        var landscapeInfo = new SKImageInfo(ScsiProtocol.DisplayWidth, ScsiProtocol.DisplayHeight, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var portraitInfo = new SKImageInfo(ScsiProtocol.DisplayHeight, ScsiProtocol.DisplayWidth, SKColorType.Bgra8888, SKAlphaType.Opaque);

        _composeLandscape = new SKBitmap(landscapeInfo);
        _composeLandscapeCanvas = new SKCanvas(_composeLandscape);

        _composePortrait = new SKBitmap(portraitInfo);
        _composePortraitCanvas = new SKCanvas(_composePortrait);

        _wirePortrait = new SKBitmap(portraitInfo);
        _wirePortraitCanvas = new SKCanvas(_wirePortrait);

        _wireLandscape = new SKBitmap(landscapeInfo);
        _wireLandscapeCanvas = new SKCanvas(_wireLandscape);

        _configService.ConfigChanged += (_, _) => SignalWakeup();
    }

    public void Start()
    {
        if (_loopTask is not null)
            return;

        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token), _cts.Token);
    }

    public void RequestImmediateRefresh() => SignalWakeup();

    private void SignalWakeup()
    {
        _forceRefresh = true;
        if (!_disposed && _refreshWakeup.CurrentCount == 0)
        {
            try { _refreshWakeup.Release(); } catch (SemaphoreFullException) { } catch (ObjectDisposedException) { }
        }
    }

    /// <summary>
    /// Activates the hardware diagnostic test pattern for the specified duration (or cancels it if already active).
    /// </summary>
    public bool ToggleTestPattern(int durationSeconds = 8)
    {
        if (IsTestPatternActive)
        {
            Interlocked.Exchange(ref _testPatternUntilUtcTicks, 0);
            SignalWakeup();
            return false;
        }

        long until = DateTime.UtcNow.AddSeconds(Math.Clamp(durationSeconds, 2, 60)).Ticks;
        Interlocked.Exchange(ref _testPatternUntilUtcTicks, until);
        SignalWakeup();
        return true;
    }

    public void HandleSystemSuspend()
    {
        _isSuspended = true;
        UpdateAudioCaptureState(false);
        UpdateScreenCaptureState(false);
        _frameIoGate.Wait();
        try
        {
            lock (_transportLock)
            {
                if (_configService.Current.General.ClearDisplayOnSleep && _transport is { IsConnected: true })
                {
                    try { _transport.Clear(); } catch { /* ignore on suspend */ }
                }

                _transport?.Disconnect();
            }
        }
        finally
        {
            _frameIoGate.Release();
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
        SignalWakeup();
    }

    public async Task StopAsync()
    {
        UpdateAudioCaptureState(false);
        UpdateScreenCaptureState(false);
        if (_cts is null)
            return;

        _cts.Cancel();
        if (_loopTask is not null)
        {
            try { await _loopTask.ConfigureAwait(false); } catch { /* expected */ }
        }

        await _frameIoGate.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_transportLock)
            {
                if (_configService.Current.General.ClearDisplayOnExit && _transport is { IsConnected: true })
                {
                    try { _transport.Clear(); } catch { /* ignore */ }
                }

                _transport?.Dispose();
                _transport = null;
            }
        }
        finally
        {
            _frameIoGate.Release();
        }

        _cts.Dispose();
        _cts = null;
        _loopTask = null;
    }

    private void UpdateAudioCaptureState(bool shouldCapture)
    {
        if (shouldCapture == _lastAudioCaptureActive)
            return;

        _lastAudioCaptureActive = shouldCapture;
        try
        {
            _onAudioCaptureActiveChanged?.Invoke(shouldCapture);
        }
        catch
        {
            // Never let audio capture errors disrupt the display loop
        }
    }

    private void UpdateScreenCaptureState(bool shouldCapture)
    {
        if (shouldCapture == _lastScreenCaptureActive)
            return;

        _lastScreenCaptureActive = shouldCapture;
        try
        {
            _onScreenCaptureActiveChanged?.Invoke(shouldCapture);
        }
        catch
        {
            // Never let screen capture errors disrupt the display loop
        }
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
                    UpdateAudioCaptureState(false);
                    UpdateScreenCaptureState(false);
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
                        await _frameIoGate.WaitAsync(ct).ConfigureAwait(false);
                        try
                        {
                            await transport.ConnectAsync(ct).ConfigureAwait(false);
                            UpdateDeviceInfo(transport.DeviceInfo);
                        }
                        finally
                        {
                            _frameIoGate.Release();
                        }
                    }
                }

                bool hasConnectedHardware = transport is { IsConnected: true };
                bool shouldRender = hasConnectedHardware || _isPreviewActive;

                bool animated = false;
                DisplayMode mode = ActiveDisplayMode;
                if (shouldRender)
                {
                    mode = _effectiveModeResolver();
                    if (mode != ActiveDisplayMode)
                    {
                        ActiveDisplayMode = mode;
                        ActiveModeChanged?.Invoke(this, mode);
                    }

                    // Strict 0% CPU gating: WASAPI runs ONLY in playing Music; ScreenCapture runs ONLY in ScreenCast
                    bool captureAudio = mode == DisplayMode.MusicNowPlaying && (_isMusicPlayingProvider?.Invoke() ?? false);
                    bool captureScreen = mode == DisplayMode.ScreenCast && !IsTestPatternActive;
                    UpdateAudioCaptureState(captureAudio);
                    UpdateScreenCaptureState(captureScreen);

                    var geometry = ScsiProtocol.ComputeFrameGeometry(config.Display.Rotation, config.Display.SwapWireAxes);
                    bool usePortraitCompose = geometry.ComposeHeight > geometry.ComposeWidth;
                    SKBitmap composeBitmap = usePortraitCompose ? _composePortrait : _composeLandscape;
                    SKCanvas composeCanvas = usePortraitCompose ? _composePortraitCanvas : _composeLandscapeCanvas;

                    bool useBigEndian = (transport?.DeviceInfo.DetectedBigEndian ?? false) ^ config.Display.InvertRgb565ByteOrder;
                    byte fblCode = transport?.DeviceInfo.FblCode ?? 0;

                    // Stage 1: Clean reset + render upright UI (or diagnostic Test Pattern) on compose surface
                    composeCanvas.ResetMatrix();
                    composeCanvas.DrawRect(0, 0, geometry.ComposeWidth, geometry.ComposeHeight, _srcClearPaint);

                    if (IsTestPatternActive)
                    {
                        ScsiProtocol.RenderTestPattern(
                            composeCanvas,
                            geometry.ComposeWidth,
                            geometry.ComposeHeight,
                            config.Display.Rotation,
                            config.Display.SwapWireAxes,
                            fblCode,
                            useBigEndian);
                        animated = false;
                    }
                    else
                    {
                        animated = _renderer.RenderFrame(
                            composeCanvas,
                            geometry.ComposeWidth,
                            geometry.ComposeHeight,
                            config,
                            mode,
                            stopwatch.Elapsed);
                    }
                    composeCanvas.ResetMatrix();

                    // Stage 2: Rotate onto exact hardware wire bitmap (240x320 or 320x240) and send atomically
                    if (hasConnectedHardware && transport is not null)
                    {
                        bool wireIsPortrait = geometry.WireHeight > geometry.WireWidth;
                        SKBitmap wireBitmap = wireIsPortrait ? _wirePortrait : _wireLandscape;
                        SKCanvas wireCanvas = wireIsPortrait ? _wirePortraitCanvas : _wireLandscapeCanvas;

                        ScsiProtocol.BlitRotatedToWire(
                            composeBitmap,
                            wireCanvas,
                            geometry.WireWidth,
                            geometry.WireHeight,
                            geometry.WireRotateClockwiseDegrees);

                        float brightness = config.Display.BrightnessPercent / 100f;
                        ScsiProtocol.ConvertBitmapToRgb565(wireBitmap, _rgb565Buffer, useBigEndian, brightness);

                        await _frameIoGate.WaitAsync(ct).ConfigureAwait(false);
                        try
                        {
                            if (!transport.SendFrameRgb565(_rgb565Buffer))
                            {
                                UpdateDeviceInfo(transport.DeviceInfo);
                            }
                        }
                        finally
                        {
                            _frameIoGate.Release();
                        }
                    }

                    // Stage 3: Upright WPF UI preview (skipped completely when window is hidden in tray)
                    if (_isPreviewActive && PreviewFrameReady is not null)
                    {
                        CopyBitmapTightBgra(composeBitmap, _previewBgraBuffer);
                        ApplyBrightnessPreviewInPlace(_previewBgraBuffer, config.Display.BrightnessPercent);
                        PreviewFrameReady.Invoke(_previewBgraBuffer, geometry.ComposeWidth, geometry.ComposeHeight);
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
                else
                {
                    UpdateAudioCaptureState(false);
                    UpdateScreenCaptureState(false);
                }

                _forceRefresh = false;

                int targetDelayMs;
                if (!animated)
                {
                    targetDelayMs = 1000;
                }
                else if (mode == DisplayMode.ScreenCast)
                {
                    int castFps = Math.Clamp(config.ScreenCast.TargetFps, 10, 20);
                    targetDelayMs = Math.Clamp(1000 / castFps, 50, 100);
                }
                else if (mode == DisplayMode.MusicNowPlaying)
                {
                    // Smooth 15-20 FPS for real Audio Spectrum Visualizer while keeping CPU/USB minimal
                    int musicFps = Math.Clamp(config.Display.GifFps, 15, 20);
                    targetDelayMs = Math.Clamp(1000 / musicFps, 50, 67);
                }
                else
                {
                    targetDelayMs = Math.Clamp(1000 / Math.Clamp(config.Display.GifFps, 1, 25), 40, 1000);
                }

                // Event-driven wait: sleeps cleanly for the full interval (1 wakeup/sec at 1 FPS)
                // and wakes instantaneously on settings/mode/preview/test-pattern changes.
                if (!_forceRefresh && !ct.IsCancellationRequested)
                {
                    await _refreshWakeup.WaitAsync(targetDelayMs, ct).ConfigureAwait(false);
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

    private static void CopyBitmapTightBgra(SKBitmap bitmap, byte[] destination)
    {
        int widthBytes = bitmap.Width * 4;
        int rowBytes = bitmap.RowBytes;
        IntPtr srcBase = bitmap.GetPixels();

        if (rowBytes == widthBytes)
        {
            Marshal.Copy(srcBase, destination, 0, widthBytes * bitmap.Height);
            return;
        }

        for (int y = 0; y < bitmap.Height; y++)
        {
            Marshal.Copy(srcBase + y * rowBytes, destination, y * widthBytes, widthBytes);
        }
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

        _composeLandscapeCanvas.Dispose();
        _composeLandscape.Dispose();
        _composePortraitCanvas.Dispose();
        _composePortrait.Dispose();
        _wirePortraitCanvas.Dispose();
        _wirePortrait.Dispose();
        _wireLandscapeCanvas.Dispose();
        _wireLandscape.Dispose();
        _srcClearPaint.Dispose();
        _frameIoGate.Dispose();
        _refreshWakeup.Dispose();
    }
}
