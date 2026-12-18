using System.Diagnostics;
using WoofDisplayManager.Core.Argb;
using WoofDisplayManager.Core.Fans;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Manages OpenRGB SDK TCP connectivity (127.0.0.1:6742), automatic reconnection,
/// post-boot / post-resume controller re-sync (+3s, +8s, +15s + periodic count watch),
/// global sync or per-device overrides, and low-overhead effect updates.
/// </summary>
public sealed class OpenRgbService : IDisposable
{
    private static readonly TimeSpan ReconnectInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PeriodicCountCheckInterval = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan[] PostConnectResyncDelays =
    [
        TimeSpan.FromSeconds(3),
        TimeSpan.FromSeconds(8),
        TimeSpan.FromSeconds(15)
    ];

    private readonly ConfigService _configService;
    private readonly Func<HardwareSnapshot> _hardwareProvider;
    private readonly Func<MediaSnapshot> _mediaProvider;
    private readonly IOpenRgbClient _client;
    private readonly ArgbEffectEngine _effectEngine = new();
    private readonly Dictionary<int, Rgb24[]> _deviceLedBuffers = new();

    private readonly SemaphoreSlim _updateWakeup = new(0, 1);
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private volatile bool _forceReconnect;
    private volatile bool _forceUpdate;
    private volatile bool _isSuspended;
    private volatile int _testingDeviceIndex = -1;
    private bool _autoLaunchAttempted;
    private bool _disposed;

    // Post-connect / post-boot re-sync schedule (+3s, +8s, +15s) to catch late-enumerating USB motherboard controllers (e.g. ASUS X670E)
    private DateTime _connectedAtUtc = DateTime.MinValue;
    private int _nextPostConnectCheckIndex = PostConnectResyncDelays.Length;
    private DateTime _lastCountCheckUtc = DateTime.MinValue;

    public bool IsConnected => _client.IsConnected;
    public uint NegotiatedProtocolVersion => _client.NegotiatedProtocolVersion;
    public string StatusText { get; private set; } = "OpenRGB non connesso (127.0.0.1:6742)";
    public IReadOnlyList<OpenRgbDeviceInfo> Devices { get; private set; } = Array.Empty<OpenRgbDeviceInfo>();
    public string CurrentPreviewColorHex { get; private set; } = "#F4F738";

    public event EventHandler<string>? StatusChanged;
    public event EventHandler<IReadOnlyList<OpenRgbDeviceInfo>>? DevicesChanged;
    public event EventHandler<string>? PreviewColorChanged;

    public OpenRgbService(
        ConfigService configService,
        HardwareMonitorService hardwareService,
        MediaSmtcService mediaService,
        IOpenRgbClient? client = null)
        : this(configService, () => hardwareService.Current, () => mediaService.Current, client)
    {
        mediaService.MediaChanged += (_, _) => RequestImmediateUpdate();
    }

    public OpenRgbService(
        ConfigService configService,
        Func<HardwareSnapshot> hardwareProvider,
        Func<MediaSnapshot> mediaProvider,
        IOpenRgbClient? client = null)
    {
        _configService = configService;
        _hardwareProvider = hardwareProvider;
        _mediaProvider = mediaProvider;
        _client = client ?? new OpenRgbSdkClient();

        _configService.ConfigChanged += (_, _) => RequestImmediateUpdate();
    }

    public void Start()
    {
        if (_loopTask is not null)
            return;

        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token), _cts.Token);
    }

    public void RequestImmediateUpdate()
    {
        _forceUpdate = true;
        if (_updateWakeup.CurrentCount == 0)
        {
            try { _updateWakeup.Release(); } catch (SemaphoreFullException) { }
        }
    }

    public void RequestReconnect()
    {
        _autoLaunchAttempted = false;
        _forceReconnect = true;
        RequestImmediateUpdate();
    }

    public void HandleSystemSuspend() => _isSuspended = true;

    public void HandleSystemResume()
    {
        _isSuspended = false;
        _forceReconnect = true;
        RequestImmediateUpdate();
    }

    /// <summary>
    /// Checks OpenRGB's live controller count and, if new devices appeared after boot/resume
    /// (e.g. ASUS TUF X670E-PLUS enumerating 4-10s after RAM), refreshes all controllers,
    /// switches all of them into Direct mode (SET_CUSTOM_MODE 1100), and immediately re-applies
    /// the saved LED color/effect. Returns true if a re-sync occurred.
    /// </summary>
    public async Task<bool> CheckAndResyncControllersAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        if (!_client.IsConnected)
            return false;

        int remoteCount = await _client.RequestControllerCountAsync(ct).ConfigureAwait(false);
        if (remoteCount < 0)
        {
            if (!_client.IsConnected)
                UpdateStatus("Connessione OpenRGB persa — riconnessione automatica...");
            return false;
        }

        bool countChanged = remoteCount != Devices.Count;
        bool anyNotDirect = Devices.Any(d => !d.IsDirectModeActive || d.LedCount <= 0);

        if (!forceRefresh && !countChanged && !anyNotDirect)
            return false;

        var refreshed = await _client.RefreshControllersAsync(forceDirectOnAll: true, ct).ConfigureAwait(false);
        if (!_client.IsConnected)
            return false;

        UpdateDevices(refreshed);
        UpdateStatus($"Connesso a OpenRGB SDK v{_client.NegotiatedProtocolVersion} ({refreshed.Count} dispositivi)");

        // Immediately push saved LED color/effect onto all controllers (including newly enumerated motherboard headers)
        await PushCurrentEffectToAllDevicesAsync(
            _configService.Current.Argb,
            nowSec: 0,
            deltaSec: 0.05,
            forceDirect: true,
            ct).ConfigureAwait(false);

        _forceUpdate = true;
        return true;
    }

    /// <summary>
    /// Flashes a single OpenRGB device Red -> Green -> Blue (650 ms each) to verify Direct mode &amp; LED addressing.
    /// </summary>
    public async Task<bool> TestDeviceLedsAsync(int deviceIndex, CancellationToken ct = default)
    {
        if (!_client.IsConnected)
            return false;

        var dev = Devices.FirstOrDefault(d => d.DeviceIndex == deviceIndex);
        if (dev is null || dev.LedCount <= 0)
            return false;

        _testingDeviceIndex = deviceIndex;
        try
        {
            if (!dev.IsDirectModeActive)
            {
                var updated = await _client.EnsureDirectModeAsync(dev, forceSend: true, ct).ConfigureAwait(false);
                ReplaceDeviceInfo(updated);
            }

            var buf = new Rgb24[dev.LedCount];
            Rgb24[] sequence = [new(255, 0, 0), new(0, 255, 0), new(0, 0, 255)];

            foreach (var color in sequence)
            {
                Array.Fill(buf, color);
                if (!await _client.UpdateDeviceLedsAsync(deviceIndex, buf, ct).ConfigureAwait(false))
                    return false;
                await Task.Delay(650, ct).ConfigureAwait(false);
            }

            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            _testingDeviceIndex = -1;
            _forceUpdate = true;
        }
    }

    public static bool TryLaunchOpenRgbServer(string? executablePath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(executablePath))
            return false;

        string exe = executablePath.Trim().Trim('"');
        if (!File.Exists(exe))
            return false;

        try
        {
            // Avoid spawning duplicate OpenRGB processes if already running
            var existing = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
            bool alreadyRunning = existing.Length > 0;
            foreach (var p in existing) p.Dispose();
            if (alreadyRunning)
                return false;

            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = "--startminimized --server",
                WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return true;
        }
        catch
        {
            return false;
        }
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

                // Post-connect / post-boot re-sync wave (+3s, +8s, +15s) + periodic controller count watch
                if (_client.IsConnected && _testingDeviceIndex < 0)
                {
                    var utcNow = DateTime.UtcNow;
                    bool shouldCheckCount = false;

                    if (_nextPostConnectCheckIndex < PostConnectResyncDelays.Length
                        && utcNow - _connectedAtUtc >= PostConnectResyncDelays[_nextPostConnectCheckIndex])
                    {
                        _nextPostConnectCheckIndex++;
                        shouldCheckCount = true;
                    }
                    else if (utcNow - _lastCountCheckUtc >= PeriodicCountCheckInterval)
                    {
                        shouldCheckCount = true;
                    }

                    if (shouldCheckCount)
                    {
                        _lastCountCheckUtc = utcNow;
                        if (await CheckAndResyncControllersAsync(forceRefresh: false, ct).ConfigureAwait(false))
                        {
                            lastStaticSignature = string.Empty;
                        }
                    }
                }

                double nowSec = sw.Elapsed.TotalSeconds;
                double deltaSec = Math.Clamp(nowSec - lastSec, 0.01, 0.5);
                lastSec = nowSec;

                var hw = _hardwareProvider();
                var media = _mediaProvider();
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
                string overridesSig = cfg.GlobalSync
                    ? string.Empty
                    : string.Join(";", cfg.DeviceOverrides.OrderBy(k => k.Key).Select(kv => $"{kv.Key}:{kv.Value.Enabled}:{kv.Value.Effect}:{kv.Value.StaticColorHex}"));
                string staticSig = $"{cfg.GlobalSync}|{cfg.GlobalEffect}|{cfg.StaticColorHex}|{cfg.BrightnessPercent}|{previewHex}|{overridesSig}|{Devices.Count}";

                if (_client.IsConnected && (hasAnimatedEffect || _forceUpdate || staticSig != lastStaticSignature))
                {
                    _forceUpdate = false;
                    lastStaticSignature = staticSig;
                    await PushCurrentEffectToAllDevicesAsync(cfg, nowSec, deltaSec, forceDirect: false, ct).ConfigureAwait(false);
                }

                int delayMs = hasAnimatedEffect ? 55 : 400;
                await _updateWakeup.WaitAsync(delayMs, ct).ConfigureAwait(false);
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

    private async Task PushCurrentEffectToAllDevicesAsync(
        ArgbConfig cfg, double nowSec, double deltaSec, bool forceDirect, CancellationToken ct)
    {
        var hw = _hardwareProvider();
        var media = _mediaProvider();
        float tempC = FanCurveEvaluator.SelectSourceTemperature(cfg.TempReactiveSource, hw);

        // Snapshot device list so iterating 0..Count-1 is immune to collection swaps during EnsureDirectModeAsync
        var deviceSnapshot = Devices;
        for (int i = 0; i < deviceSnapshot.Count; i++)
        {
            var dev = deviceSnapshot[i];
            if (dev.LedCount <= 0 || dev.DeviceIndex == _testingDeviceIndex)
                continue;

            try
            {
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

                if (forceDirect || !dev.IsDirectModeActive)
                {
                    var switched = await _client.EnsureDirectModeAsync(dev, forceSend: forceDirect, ct).ConfigureAwait(false);
                    ReplaceDeviceInfo(switched);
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
                    if (!_client.IsConnected)
                    {
                        UpdateStatus("Connessione OpenRGB persa — riconnessione automatica...");
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Isolate per-controller failure so remaining devices still receive UpdateLeds
                if (!_client.IsConnected)
                {
                    UpdateStatus("Connessione OpenRGB persa — riconnessione automatica...");
                    break;
                }
            }
        }
    }

    private void SchedulePostConnectResyncWave()
    {
        _connectedAtUtc = DateTime.UtcNow;
        _lastCountCheckUtc = _connectedAtUtc;
        _nextPostConnectCheckIndex = 0;
    }

    private async Task TryConnectAsync(ArgbConfig cfg, CancellationToken ct)
    {
        try
        {
            UpdateStatus($"Connessione a OpenRGB SDK ({cfg.Host}:{cfg.Port})...");
            var devices = await _client.ConnectAsync(cfg.Host, cfg.Port, ct).ConfigureAwait(false);
            SchedulePostConnectResyncWave();
            UpdateDevices(devices);
            UpdateStatus($"Connesso a OpenRGB SDK v{_client.NegotiatedProtocolVersion} ({devices.Count} dispositivi)");
            _forceUpdate = true;
            return;
        }
        catch
        {
            // If configured and not yet attempted, launch OpenRGB.exe --startminimized --server in background
            if (cfg.AutoLaunchOpenRgb && !_autoLaunchAttempted && !string.IsNullOrWhiteSpace(cfg.OpenRgbExecutablePath))
            {
                _autoLaunchAttempted = true;
                if (TryLaunchOpenRgbServer(cfg.OpenRgbExecutablePath))
                {
                    UpdateStatus("Avvio OpenRGB SDK in background...");
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
                        var devices = await _client.ConnectAsync(cfg.Host, cfg.Port, ct).ConfigureAwait(false);
                        SchedulePostConnectResyncWave();
                        UpdateDevices(devices);
                        UpdateStatus($"Connesso a OpenRGB SDK v{_client.NegotiatedProtocolVersion} ({devices.Count} dispositivi)");
                        _forceUpdate = true;
                        return;
                    }
                    catch
                    {
                        // Server may still be initializing; next 5s retry will pick it up
                    }
                }
            }

            UpdateDevices(Array.Empty<OpenRgbDeviceInfo>());
            UpdateStatus($"OpenRGB SDK non raggiungibile su {cfg.Host}:{cfg.Port} — nuovo tentativo ogni 5s");
        }
    }

    private void ReplaceDeviceInfo(OpenRgbDeviceInfo updated)
    {
        var list = Devices.ToList();
        int idx = list.FindIndex(d => d.DeviceIndex == updated.DeviceIndex);
        if (idx >= 0)
        {
            list[idx] = updated;
            UpdateDevices(list);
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
        _updateWakeup.Dispose();
    }
}
