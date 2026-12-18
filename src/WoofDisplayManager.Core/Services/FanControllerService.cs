using LibreHardwareMonitor.Hardware;
using WoofDisplayManager.Core.Fans;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Controls motherboard PWM fan channels (e.g. ASUS TUF GAMING X670E-PLUS SuperIO Nuvoton chip)
/// via LibreHardwareMonitorLib with hysteresis, smoothing, emergency thermal fail-safe (default 85°C -> 100%),
/// and mandatory BIOS default restoration on disable/sleep/exit.
/// </summary>
public sealed class FanControllerService : IDisposable
{
    private readonly ConfigService _configService;
    private readonly HardwareMonitorService _hardwareService;
    private readonly Func<FpsSnapshot> _fpsProvider;
    private readonly AutoSmartFanState _autoSmartState = new();
    private readonly Dictionary<string, FanCurveEvaluator> _evaluators = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _softwareControlledIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _stateLock = new();

    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private volatile bool _isSuspended;
    private bool _disposed;

    public IReadOnlyList<FanChannelSnapshot> Channels { get; private set; } = Array.Empty<FanChannelSnapshot>();
    public bool IsAutoSmartEnabled => _configService.Current.Fans.Enabled && _configService.Current.Fans.AutoSmartEnabled;
    public bool IsAutoSmartGamingActive { get; private set; }
    public string ActiveGameProcessName { get; private set; } = string.Empty;

    public event EventHandler<IReadOnlyList<FanChannelSnapshot>>? ChannelsUpdated;

    public FanControllerService(
        ConfigService configService,
        HardwareMonitorService hardwareService,
        Func<FpsSnapshot>? fpsProvider = null)
    {
        _configService = configService;
        _hardwareService = hardwareService;
        _fpsProvider = fpsProvider ?? (() => FpsSnapshot.Empty);

        // Safety net: restore BIOS fan control if process exits abnormally
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
    }

    public void Start()
    {
        if (_loopTask is not null)
            return;

        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => ControlLoopAsync(_cts.Token), _cts.Token);
    }

    public void HandleSystemSuspend()
    {
        _isSuspended = true;
        RestoreDefaultFanControl();
    }

    public void HandleSystemResume()
    {
        _isSuspended = false;
    }

    /// <summary>
    /// Mandatory Fail-Safe: returns all software-overridden PWM channels back to motherboard BIOS control.
    /// </summary>
    public void RestoreDefaultFanControl()
    {
        if (!OperatingSystem.IsWindows())
            return;

        lock (_hardwareService.SyncRoot)
        {
            var computer = _hardwareService.Computer;
            if (computer is null)
                return;

            foreach (var entry in EnumerateControlSensorsUnlocked(computer))
            {
                if (_softwareControlledIds.Contains(entry.Id) && entry.ControlSensor.Control is not null)
                {
                    try
                    {
                        entry.ControlSensor.Control.SetDefault();
                    }
                    catch
                    {
                        // Ignore hardware access glitches during shutdown
                    }
                }
            }

            _softwareControlledIds.Clear();
        }
    }

    public FanCurveConfig GetOrCreateCurveConfig(string controlIdentifier, string displayName)
    {
        var existing = _configService.Current.Fans.Curves.FirstOrDefault(
            c => c.ControlIdentifier.Equals(controlIdentifier, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
            return existing;

        var created = new FanCurveConfig
        {
            ControlIdentifier = controlIdentifier,
            DisplayName = displayName,
            Enabled = false
        };

        _configService.Update(cfg => cfg.Fans.Curves.Add(created));
        return created;
    }

    /// <summary>
    /// Applies a global 1-click preset (Silent, Balanced, Performance, FullSpeed, BiosAuto, AutoSmart)
    /// to all detected fan channels and immediately refreshes hardware state.
    /// </summary>
    public void ApplyGlobalPreset(FanGlobalPreset preset)
    {
        IReadOnlyList<FanChannelSnapshot> snapshot;
        lock (_stateLock)
        {
            snapshot = Channels;
        }

        var targets = snapshot.Select(c => (c.ControlIdentifier, string.IsNullOrEmpty(c.OriginalName) ? c.DisplayName : c.OriginalName)).ToList();

        _configService.Update(cfg =>
        {
            FanPresets.ApplyGlobalPreset(cfg.Fans, targets, preset);
        });

        _autoSmartState.Reset();
        foreach (var ev in _evaluators.Values)
            ev.Reset();

        if (preset == FanGlobalPreset.BiosAuto)
        {
            RestoreDefaultFanControl();
        }

        // Refresh snapshots immediately so UI reflects the change without waiting for the next poll tick
        try { UpdateFansOnce(); } catch { /* ignore */ }
    }

    /// <summary>
    /// Saves or clears (when null/empty) a custom user-defined display name for a fan channel.
    /// </summary>
    public void SetCustomFanName(string controlIdentifier, string? customName)
    {
        if (string.IsNullOrWhiteSpace(controlIdentifier))
            return;

        _configService.Update(cfg =>
        {
            FanPresets.SetCustomName(cfg.Fans, controlIdentifier, customName);
        });

        // Immediately update cached channel snapshots so UI shows the renamed fan right away
        List<FanChannelSnapshot> updated;
        lock (_stateLock)
        {
            updated = Channels.Select(ch =>
            {
                if (!string.Equals(ch.ControlIdentifier, controlIdentifier, StringComparison.OrdinalIgnoreCase))
                    return ch;

                string orig = string.IsNullOrWhiteSpace(ch.OriginalName) ? ch.DisplayName : ch.OriginalName;
                string resolved = FanPresets.ResolveDisplayName(_configService.Current.Fans, ch.ControlIdentifier, orig);
                return ch with { DisplayName = resolved, OriginalName = orig };
            }).ToList();

            Channels = updated;
        }

        ChannelsUpdated?.Invoke(this, updated);
    }

    private async Task ControlLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!_isSuspended)
                {
                    UpdateFansOnce();
                }
            }
            catch
            {
                // Keep fan controller resilient
            }

            int delayMs = Math.Clamp(_configService.Current.Fans.PollIntervalMs, 500, 5000);
            try
            {
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void UpdateFansOnce()
    {
        var config = _configService.Current;
        var hwSnapshot = _hardwareService.Current;
        var fpsSnapshot = _fpsProvider();
        var results = new List<FanChannelSnapshot>();

        bool autoSmartActive = config.Fans.Enabled && config.Fans.AutoSmartEnabled;
        if (autoSmartActive)
        {
            _autoSmartState.Update(fpsSnapshot.IsGameActive, DateTime.UtcNow, out bool inGame);
            IsAutoSmartGamingActive = inGame;
            ActiveGameProcessName = fpsSnapshot.IsGameActive ? fpsSnapshot.ActiveProcessName : string.Empty;
        }
        else
        {
            IsAutoSmartGamingActive = false;
            ActiveGameProcessName = string.Empty;
        }

        bool hardwareFound = false;

        if (OperatingSystem.IsWindows())
        {
            lock (_hardwareService.SyncRoot)
            {
                var computer = _hardwareService.Computer;
                if (computer is not null)
                {
                    var entries = EnumerateControlSensorsUnlocked(computer);
                    hardwareFound = entries.Count > 0;

                    foreach (var entry in entries)
                    {
                        var curve = config.Fans.Curves.FirstOrDefault(
                            c => c.ControlIdentifier.Equals(entry.Id, StringComparison.OrdinalIgnoreCase));

                        float currentPwm = entry.ControlSensor.Value ?? 0f;
                        float currentRpm = entry.RpmSensor?.Value ?? 0f;
                        float sourceTemp = curve is not null
                            ? FanCurveEvaluator.SelectSourceTemperature(curve.SensorSource, hwSnapshot)
                            : FanCurveEvaluator.SelectSourceTemperature(FanSensorSource.MaxCpuGpu, hwSnapshot);

                        bool shouldControl = config.Fans.Enabled && (autoSmartActive || curve is { Enabled: true });
                        float targetPwm = currentPwm;
                        bool isEmergency = false;

                        if (shouldControl && entry.ControlSensor.Control is not null)
                        {
                            if (autoSmartActive)
                            {
                                targetPwm = _autoSmartState.EvaluateTargetPwm(sourceTemp, config.Fans.EmergencyTemperatureC, out isEmergency);
                            }
                            else if (curve is not null)
                            {
                                var evaluator = GetEvaluator(entry.Id);
                                targetPwm = evaluator.EvaluateNext(curve, sourceTemp, config.Fans.EmergencyTemperatureC, out isEmergency);
                            }

                            try
                            {
                                entry.ControlSensor.Control.SetSoftware(targetPwm);
                                _softwareControlledIds.Add(entry.Id);
                            }
                            catch
                            {
                                // SuperIO write may fail on locked/unsupported headers
                            }
                        }
                        else if (_softwareControlledIds.Contains(entry.Id) && entry.ControlSensor.Control is not null)
                        {
                            try
                            {
                                entry.ControlSensor.Control.SetDefault();
                            }
                            catch { /* ignore */ }
                            _softwareControlledIds.Remove(entry.Id);
                            GetEvaluator(entry.Id).Reset();
                        }

                        string resolvedName = FanPresets.ResolveDisplayName(config.Fans, entry.Id, entry.DisplayName);

                        results.Add(new FanChannelSnapshot(
                            ControlIdentifier: entry.Id,
                            DisplayName: resolvedName,
                            CurrentPwmPercent: currentPwm,
                            CurrentRpm: currentRpm,
                            TargetPwmPercent: targetPwm,
                            SourceTempC: sourceTemp,
                            IsControlled: shouldControl,
                            IsEmergencyOverride: isEmergency,
                            IsSimulated: false,
                            OriginalName: entry.DisplayName));
                    }
                }
            }
        }

        // If Mock Display mode is enabled and no physical SuperIO channels were detected,
        // expose 3 virtual ASUS TUF X670E-PLUS headers so the curve editor can be tested interactively.
        if (!hardwareFound && config.Display.UseMockDisplay)
        {
            results.AddRange(BuildSimulatedChannels(config, hwSnapshot, autoSmartActive));
        }

        lock (_stateLock)
        {
            Channels = results;
        }

        ChannelsUpdated?.Invoke(this, results);
    }

    private List<FanChannelSnapshot> BuildSimulatedChannels(AppConfig config, HardwareSnapshot hw, bool autoSmartActive)
    {
        (string id, string name, float maxRpm)[] virtualFans =
        [
            ("/mock/asus-x670e/control/0", "CPU_FAN (Simulato)", 2200f),
            ("/mock/asus-x670e/control/1", "AIO_RAD (Simulato)", 2000f),
            ("/mock/asus-x670e/control/2", "CHA_FAN1 (Simulato)", 1600f)
        ];

        var list = new List<FanChannelSnapshot>(virtualFans.Length);
        float fallbackTemp = hw.HasHardwareData ? hw.CpuTempC : 48f;

        foreach (var (id, name, maxRpm) in virtualFans)
        {
            var curve = config.Fans.Curves.FirstOrDefault(
                c => c.ControlIdentifier.Equals(id, StringComparison.OrdinalIgnoreCase));

            float sourceTemp = curve is not null && hw.HasHardwareData
                ? FanCurveEvaluator.SelectSourceTemperature(curve.SensorSource, hw)
                : fallbackTemp;

            bool shouldControl = config.Fans.Enabled && (autoSmartActive || curve is { Enabled: true });
            float pwm = 40f;
            bool isEmergency = false;

            if (shouldControl)
            {
                if (autoSmartActive)
                {
                    pwm = _autoSmartState.EvaluateTargetPwm(sourceTemp, config.Fans.EmergencyTemperatureC, out isEmergency);
                }
                else if (curve is not null)
                {
                    pwm = GetEvaluator(id).EvaluateNext(curve, sourceTemp, config.Fans.EmergencyTemperatureC, out isEmergency);
                }
            }

            string resolvedName = FanPresets.ResolveDisplayName(config.Fans, id, name);

            list.Add(new FanChannelSnapshot(
                ControlIdentifier: id,
                DisplayName: resolvedName,
                CurrentPwmPercent: pwm,
                CurrentRpm: (float)Math.Round(maxRpm * (pwm / 100f)),
                TargetPwmPercent: pwm,
                SourceTempC: sourceTemp,
                IsControlled: shouldControl,
                IsEmergencyOverride: isEmergency,
                IsSimulated: true,
                OriginalName: name));
        }

        return list;
    }

    private FanCurveEvaluator GetEvaluator(string id)
    {
        if (!_evaluators.TryGetValue(id, out var ev))
        {
            ev = new FanCurveEvaluator();
            _evaluators[id] = ev;
        }
        return ev;
    }

    private static List<HardwareFanEntry> EnumerateControlSensorsUnlocked(Computer computer)
    {
        var list = new List<HardwareFanEntry>();

        foreach (IHardware hw in computer.Hardware)
        {
            if (hw.HardwareType is HardwareType.Motherboard
                or HardwareType.SuperIO
                or HardwareType.EmbeddedController
                or HardwareType.Cooler)
            {
                CollectControlsFromHardware(hw, list);
                foreach (IHardware sub in hw.SubHardware)
                {
                    CollectControlsFromHardware(sub, list);
                }
            }
        }

        return list;
    }

    private static void CollectControlsFromHardware(IHardware hw, List<HardwareFanEntry> target)
    {
        var rpmByIndex = new Dictionary<int, ISensor>();
        foreach (ISensor s in hw.Sensors)
        {
            if (s.SensorType == SensorType.Fan)
                rpmByIndex[s.Index] = s;
        }

        foreach (ISensor s in hw.Sensors)
        {
            if (s.SensorType == SensorType.Control && s.Control is not null)
            {
                rpmByIndex.TryGetValue(s.Index, out var rpm);
                string displayName = string.IsNullOrWhiteSpace(hw.Name)
                    ? s.Name
                    : $"{s.Name} ({hw.Name})";
                target.Add(new HardwareFanEntry(s.Identifier.ToString(), displayName, s, rpm));
            }
        }
    }

    private void OnProcessExit(object? sender, EventArgs e)
    {
        RestoreDefaultFanControl();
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

        RestoreDefaultFanControl();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        try { StopAsync().GetAwaiter().GetResult(); } catch { /* ignore */ }
    }

    private sealed record HardwareFanEntry(
        string Id,
        string DisplayName,
        ISensor ControlSensor,
        ISensor? RpmSensor);
}
