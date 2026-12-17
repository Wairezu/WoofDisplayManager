using System.Diagnostics;
using WoofDisplayManager.Core.Argb;
using WoofDisplayManager.Core.Fans;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Manages OpenRGB SDK TCP connectivity (127.0.0.1:6742), automatic reconnection,
/// global sync or per-device overrides, and low-overhead effect updates.
/// </summary>
public sealed class OpenRgbService : IDisposable
{
    private static readonly TimeSpan ReconnectInterval = TimeSpan.FromSeconds(5);

    private readonly ConfigService _configService;
    private readonly HardwareMonitorService _hardwareService;
    private readonly MediaSmtcService _mediaService;
    private readonly OpenRgbSdkClient _client = new();
    private readonly ArgbEffectEngine _effectEngine = new();
    private readonly Dictionary<int, Rgb24[]> _deviceLedBuffers = new();

    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private volatile bool _forceReconnect;
    private volatile bool _forceUpdate;
    private volatile bool _isSuspended;
    private bool _disposed;

    public bool IsConnected => _client.IsConnected;
    public string StatusText { get; private set; } = "OpenRGB non connesso (127.0.0.1:6742)";
    public IReadOnlyList<OpenRgbDeviceInfo> Devices { get; private set; } = Array.Empty<OpenRgbDeviceInfo>();
    public string CurrentPreviewColorHex { get; private set; } = "#00D4FF";

    public event EventHandler<string>? StatusChanged;
    public event EventHandler<IReadOnlyList<OpenRgbDeviceInfo>>? DevicesChanged;
    public event EventHandler<string>? PreviewColorChanged;

    public OpenRgbService(
        ConfigService configService,
        HardwareMonitorService hardwareService,
        MediaSmtcService mediaService)
    {
        _configService = configService;
        _hardwareService = hardwareService;
        _mediaService = mediaService;

        _configService.ConfigChanged += (_, _) => _forceUpdate = true;
        _mediaService.MediaChanged += (_, _) => _forceUpdate = true;
    }

    public void Start()
    {
        if (_loopTask is not null)
            return;

        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token), _cts.Token);
    }

    public void RequestReconnect() => _forceReconnect = true;
    public void HandleSystemSuspend() => _isSuspended = true;
    public void HandleSystemResume()
    {
        _isSuspended = false;
        _forceReconnect = true;
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        double lastSec = 0;
        DateTime lastReconnect = DateTime.MinValue;
        string lastStaticSignature = string.Empty;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var cfg = _configService.Current.Argb;

                if (_isSuspended || !cfg.Enabled)
                {
                    if (_client.IsConnected)
                    {
                        _client.Disconnect();
                        UpdateStatus("Controllo ARGB disattivato");
                        UpdateDevices(Array.Empty<OpenRgbDeviceInfo>());
                    }

                    await Task.Delay(500, ct).ConfigureAwait(false);
                    continue;
                }

                if (_forceReconnect || !_client.IsConnected)
                {
                    if (_forceReconnect || DateTime.UtcNow - lastReconnect >= ReconnectInterval)
                    {
                        _forceReconnect = false;
                        lastReconnect = DateTime.UtcNow;
                        await TryConnectAsync(cfg, ct).ConfigureAwait(false);
                        lastStaticSignature = string.Empty;
                    }
                }

                double nowSec = sw.Elapsed.TotalSeconds;
                double deltaSec = Math.Clamp(nowSec - lastSec, 0.01, 0.5);
                lastSec = nowSec;

                var hw = _hardwareService.Current;
                var media = _mediaService.Current;
                float tempC = FanCurveEvaluator.SelectSourceTemperature(cfg.TempReactiveSource, hw);

                var previewColor = _effectEngine.ComputeBaseColor(
                    cfg.GlobalEffect,
                    cfg.StaticColorHex,
                    cfg.BrightnessPercent,
                    cfg.EffectSpeed,
                    tempC,
                    cfg.TempColdC,
                    cfg.TempWarmC,
                    cfg.TempHotC,
                    media.DominantColorHex,
                    nowSec,
                    deltaSec);

                string previewHex = previewColor.ToHex();
                if (!string.Equals(previewHex, CurrentPreviewColorHex, StringComparison.Ordinal))
                {
                    CurrentPreviewColorHex = previewHex;
                    PreviewColorChanged?.Invoke(this, previewHex);
                }

                bool hasAnimatedEffect = IsEffectAnimated(cfg);
                string staticSig = $"{cfg.GlobalSync}|{cfg.GlobalEffect}|{cfg.StaticColorHex}|{cfg.BrightnessPercent}|{previewHex}";

                if (_client.IsConnected && (hasAnimatedEffect || _forceUpdate || staticSig != lastStaticSignature))
                {
                    _forceUpdate = false;
                    lastStaticSignature = staticSig;

                    foreach (var dev in Devices)
                    {
                        if (dev.LedCount <= 0)
                            continue;

                        ArgbEffectMode devEffect = cfg.GlobalEffect;
                        string devHex = cfg.StaticColorHex;

                        if (!cfg.GlobalSync && cfg.DeviceOverrides.TryGetValue(dev.Name, out var ov))
                        {
                            if (!ov.Enabled)
                                devEffect = ArgbEffectMode.Off;
                            else
                            {
                                devEffect = ov.Effect;
                                devHex = ov.StaticColorHex;
                            }
                        }

                        if (!_deviceLedBuffers.TryGetValue(dev.DeviceIndex, out var buf) || buf.Length != dev.LedCount)
                        {
                            buf = new Rgb24[dev.LedCount];
                            _deviceLedBuffers[dev.DeviceIndex] = buf;
                        }

                        _effectEngine.FillDeviceLedBuffer(
                            buf,
                            devEffect,
                            devHex,
                            cfg.BrightnessPercent,
                            cfg.EffectSpeed,
                            tempC,
                            cfg.TempColdC,
                            cfg.TempWarmC,
                            cfg.TempHotC,
                            media.DominantColorHex,
                            nowSec,
                            deltaSec);

                        if (!await _client.UpdateDeviceLedsAsync(dev.DeviceIndex, buf, ct).ConfigureAwait(false))
                        {
                            UpdateStatus("Connessione OpenRGB persa — riconnessione automatica...");
                            break;
                        }
                    }
                }

                int delayMs = hasAnimatedEffect ? 55 : 400;
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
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

    private async Task TryConnectAsync(ArgbConfig cfg, CancellationToken ct)
    {
        try
        {
            UpdateStatus($"Connessione a OpenRGB SDK ({cfg.Host}:{cfg.Port})...");
            var devices = await _client.ConnectAsync(cfg.Host, cfg.Port, ct).ConfigureAwait(false);
            UpdateDevices(devices);
            UpdateStatus($"Connesso a OpenRGB ({devices.Count} dispositivi rilevati)");
        }
        catch
        {
            UpdateDevices(Array.Empty<OpenRgbDeviceInfo>());
            UpdateStatus($"OpenRGB SDK non raggiungibile su {cfg.Host}:{cfg.Port} — nuovo tentativo ogni 5s");
        }
    }

    private static bool IsEffectAnimated(ArgbConfig cfg)
    {
        if (cfg.GlobalSync)
        {
            return cfg.GlobalEffect is ArgbEffectMode.Breathing
                or ArgbEffectMode.Rainbow
                or ArgbEffectMode.TemperatureReactive
                or ArgbEffectMode.MusicSync;
        }

        return cfg.DeviceOverrides.Values.Any(v => v.Enabled && v.Effect is ArgbEffectMode.Breathing
            or ArgbEffectMode.Rainbow
            or ArgbEffectMode.TemperatureReactive
            or ArgbEffectMode.MusicSync);
    }

    private void UpdateStatus(string status)
    {
        if (string.Equals(StatusText, status, StringComparison.Ordinal))
            return;
        StatusText = status;
        StatusChanged?.Invoke(this, status);
    }

    private void UpdateDevices(IReadOnlyList<OpenRgbDeviceInfo> devices)
    {
        Devices = devices;
        DevicesChanged?.Invoke(this, devices);
    }

    public async Task StopAsync()
    {
        if (_cts is not null)
        {
            _cts.Cancel();
            if (_loopTask is not null)
            {
                try { await _loopTask.ConfigureAwait(false); } catch { /* ignore */ }
            }
            _cts.Dispose();
            _cts = null;
            _loopTask = null;
        }

        _client.Disconnect();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { StopAsync().GetAwaiter().GetResult(); } catch { /* ignore */ }
        _client.Dispose();
    }
}
