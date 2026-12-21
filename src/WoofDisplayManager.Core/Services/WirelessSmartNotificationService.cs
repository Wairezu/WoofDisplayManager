using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

public enum WirelessNotificationKind
{
    LowBattery = 0,
    ChargeComplete = 1,
    Disconnected = 2,
    Connected = 3
}

public sealed record WirelessSmartNotification(
    WirelessNotificationKind Kind,
    string StableDeviceId,
    string DeviceDisplayName,
    WirelessDeviceKind DeviceKind,
    int? BatteryPercent,
    bool IsUrgent,
    DateTime TimestampUtc)
{
    public string GetTitle(string languageCode)
    {
        bool en = string.Equals(languageCode, "en", StringComparison.OrdinalIgnoreCase);
        return Kind switch
        {
            WirelessNotificationKind.LowBattery => en
                ? $"Low battery — {DeviceDisplayName}"
                : $"Batteria scarica — {DeviceDisplayName}",
            WirelessNotificationKind.ChargeComplete => en
                ? $"Charge complete — {DeviceDisplayName}"
                : $"Ricarica completata — {DeviceDisplayName}",
            WirelessNotificationKind.Disconnected => en
                ? $"Device disconnected — {DeviceDisplayName}"
                : $"Dispositivo disconnesso — {DeviceDisplayName}",
            WirelessNotificationKind.Connected => en
                ? $"Device connected — {DeviceDisplayName}"
                : $"Dispositivo connesso — {DeviceDisplayName}",
            _ => DeviceDisplayName
        };
    }

    public string GetBody(string languageCode)
    {
        bool en = string.Equals(languageCode, "en", StringComparison.OrdinalIgnoreCase);
        return Kind switch
        {
            WirelessNotificationKind.LowBattery => en
                ? $"Device battery is at {BatteryPercent ?? 0}%."
                : $"La batteria del dispositivo è al {BatteryPercent ?? 0}%.",
            WirelessNotificationKind.ChargeComplete => en
                ? "The device has reached 100% battery."
                : "Il dispositivo ha raggiunto il 100% di batteria.",
            WirelessNotificationKind.Disconnected => en
                ? "Connection to the device was lost."
                : "La connessione con il dispositivo è stata interrotta.",
            WirelessNotificationKind.Connected => en
                ? "The device is now available."
                : "Il dispositivo è ora disponibile.",
            _ => string.Empty
        };
    }
}

/// <summary>
/// Pure, deterministic event engine for WOOF Wireless Smart Notifications:
///  1. Low Battery (global + per-device threshold, +5% hysteresis anti-spam)
///  2. Charge Complete (fires ONLY after an observed charging cycle or &lt;100% -&gt; 100% transition; NEVER on boot)
///  3. Disconnected (10-second confirmation grace window to prevent transient false positives)
///  4. Connected (silent seeding on first snapshot at app startup; fires only for genuinely new connections)
///  5. Gaming Mode filtering (silences non-urgent alerts when IsGameActive &amp;&amp; SilenceNonUrgentDuringGaming)
/// </summary>
public sealed class WirelessSmartNotificationEngine
{
    public static readonly TimeSpan DefaultDisconnectConfirmDelay = TimeSpan.FromSeconds(10);
    private const int LowBatteryHysteresisDelta = 5;

    private readonly Dictionary<string, TrackedDevice> _tracked = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _disconnectConfirmDelay;
    private bool _isSeeded;

    public WirelessSmartNotificationEngine(TimeSpan? disconnectConfirmDelay = null)
    {
        _disconnectConfirmDelay = disconnectConfirmDelay ?? DefaultDisconnectConfirmDelay;
    }

    public IReadOnlyList<WirelessSmartNotification> ProcessSnapshot(
        IReadOnlyList<WirelessDeviceState> currentStates,
        BatteryMonitorConfig config,
        bool isGameActive,
        DateTime utcNow)
    {
        // Silent boot seeding: register all already-present devices without firing Connected or ChargeComplete alerts
        if (!_isSeeded)
        {
            _isSeeded = true;
            foreach (var dev in currentStates)
            {
                _tracked[dev.StableDeviceId] = new TrackedDevice
                {
                    LastState = dev,
                    IsCurrentlyConnected = dev.IsConnected,
                    WasObservedCharging = dev.ChargingState == WirelessChargingState.Charging,
                    LastObservedBatteryPercent = dev.BatteryPercent,
                    ChargeCompleteNotified = dev.BatteryPercent == 100
                };
            }

            return Array.Empty<WirelessSmartNotification>();
        }

        var emitted = new List<WirelessSmartNotification>();
        var presentIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var dev in currentStates)
        {
            presentIds.Add(dev.StableDeviceId);

            if (!_tracked.TryGetValue(dev.StableDeviceId, out var entry))
            {
                entry = new TrackedDevice
                {
                    LastState = dev,
                    IsCurrentlyConnected = dev.IsConnected,
                    WasObservedCharging = dev.ChargingState == WirelessChargingState.Charging,
                    LastObservedBatteryPercent = dev.BatteryPercent
                };
                _tracked[dev.StableDeviceId] = entry;

                if (dev.IsConnected && ShouldEmit(WirelessNotificationKind.Connected, dev.StableDeviceId, config, isGameActive))
                {
                    emitted.Add(BuildNotification(WirelessNotificationKind.Connected, dev, isUrgent: false, utcNow));
                }

                EvaluateBatteryRules(entry, dev, config, isGameActive, utcNow, emitted);
                continue;
            }

            // Reconnection or cancel pending disconnect within 10s grace period
            if (dev.IsConnected)
            {
                bool wasPendingDisconnect = entry.PendingDisconnectSinceUtc.HasValue;
                bool wasAlreadyNotifiedDisconnected = !entry.IsCurrentlyConnected;

                entry.PendingDisconnectSinceUtc = null;
                entry.IsCurrentlyConnected = true;

                if (wasAlreadyNotifiedDisconnected && !wasPendingDisconnect)
                {
                    if (ShouldEmit(WirelessNotificationKind.Connected, dev.StableDeviceId, config, isGameActive))
                        emitted.Add(BuildNotification(WirelessNotificationKind.Connected, dev, isUrgent: false, utcNow));
                }

                EvaluateBatteryRules(entry, dev, config, isGameActive, utcNow, emitted);
            }
            else if (entry.IsCurrentlyConnected)
            {
                MarkPendingDisconnect(entry, utcNow);
            }

            entry.LastState = dev;
        }

        // Devices that vanished from the snapshot enter PendingDisconnect (10s grace)
        foreach (var kv in _tracked)
        {
            if (presentIds.Contains(kv.Key))
                continue;

            var entry = kv.Value;
            if (entry.IsCurrentlyConnected)
            {
                MarkPendingDisconnect(entry, utcNow);
            }
        }

        EvaluatePendingDisconnectsCore(config, isGameActive, utcNow, emitted);
        return emitted;
    }

    /// <summary>
    /// Evaluates whether any pending disconnect has crossed the 10-second confirmation window.
    /// </summary>
    public IReadOnlyList<WirelessSmartNotification> EvaluatePendingDisconnects(
        BatteryMonitorConfig config,
        bool isGameActive,
        DateTime utcNow)
    {
        if (!_isSeeded)
            return Array.Empty<WirelessSmartNotification>();

        var emitted = new List<WirelessSmartNotification>();
        EvaluatePendingDisconnectsCore(config, isGameActive, utcNow, emitted);
        return emitted;
    }

    private void EvaluatePendingDisconnectsCore(
        BatteryMonitorConfig config,
        bool isGameActive,
        DateTime utcNow,
        List<WirelessSmartNotification> emitted)
    {
        foreach (var entry in _tracked.Values)
        {
            if (!entry.IsCurrentlyConnected || !entry.PendingDisconnectSinceUtc.HasValue)
                continue;

            if ((utcNow - entry.PendingDisconnectSinceUtc.Value) < _disconnectConfirmDelay)
                continue;

            entry.IsCurrentlyConnected = false;
            entry.PendingDisconnectSinceUtc = null;

            if (ShouldEmit(WirelessNotificationKind.Disconnected, entry.LastState.StableDeviceId, config, isGameActive))
            {
                emitted.Add(BuildNotification(WirelessNotificationKind.Disconnected, entry.LastState, isUrgent: false, utcNow));
            }
        }
    }

    private static void MarkPendingDisconnect(TrackedDevice entry, DateTime utcNow)
    {
        if (!entry.PendingDisconnectSinceUtc.HasValue)
            entry.PendingDisconnectSinceUtc = utcNow;
    }

    private static void EvaluateBatteryRules(
        TrackedDevice entry,
        WirelessDeviceState dev,
        BatteryMonitorConfig config,
        bool isGameActive,
        DateTime utcNow,
        List<WirelessSmartNotification> emitted)
    {
        int threshold = ResolveEffectiveThreshold(dev.StableDeviceId, config);
        int rearmLevel = Math.Min(100, threshold + LowBatteryHysteresisDelta);

        // Track genuine charging cycles
        bool isCharging = dev.ChargingState == WirelessChargingState.Charging;
        bool isFullyCharged = dev.ChargingState == WirelessChargingState.FullyCharged;
        bool hasKnownPluggedCharge = isCharging || isFullyCharged || dev.ChargingState == WirelessChargingState.PluggedNotCharging;

        if (isCharging)
        {
            entry.WasObservedCharging = true;
        }

        if (dev.HasBatteryLevel)
        {
            int level = dev.BatteryPercent!.Value;

            // --- Automation 1: Low Battery with +5% hysteresis anti-spam ---
            if (isCharging || isFullyCharged || level > rearmLevel)
            {
                entry.LowBatteryNotified = false;
            }
            else if (level <= threshold && !entry.LowBatteryNotified)
            {
                entry.LowBatteryNotified = true;
                if (ShouldEmit(WirelessNotificationKind.LowBattery, dev.StableDeviceId, config, isGameActive))
                {
                    emitted.Add(BuildNotification(WirelessNotificationKind.LowBattery, dev, isUrgent: true, utcNow));
                }
            }

            // --- Automation 2: Charge Complete (STRICTLY requires observed charging cycle or <100% -> 100% with charging status) ---
            if (level < 95)
            {
                entry.ChargeCompleteNotified = false;
            }

            bool transitionedBelow100To100 = entry.LastObservedBatteryPercent.HasValue
                && entry.LastObservedBatteryPercent.Value < 100
                && level == 100
                && hasKnownPluggedCharge;

            bool reachedFullAfterObservedCharge = entry.WasObservedCharging
                && (level == 100 || isFullyCharged);

            if ((reachedFullAfterObservedCharge || transitionedBelow100To100) && !entry.ChargeCompleteNotified)
            {
                entry.ChargeCompleteNotified = true;
                entry.WasObservedCharging = false;

                if (ShouldEmit(WirelessNotificationKind.ChargeComplete, dev.StableDeviceId, config, isGameActive))
                {
                    emitted.Add(BuildNotification(WirelessNotificationKind.ChargeComplete, dev, isUrgent: false, utcNow));
                }
            }

            entry.LastObservedBatteryPercent = level;
        }
        else if (isFullyCharged && entry.WasObservedCharging && !entry.ChargeCompleteNotified)
        {
            entry.ChargeCompleteNotified = true;
            entry.WasObservedCharging = false;

            if (ShouldEmit(WirelessNotificationKind.ChargeComplete, dev.StableDeviceId, config, isGameActive))
            {
                emitted.Add(BuildNotification(WirelessNotificationKind.ChargeComplete, dev, isUrgent: false, utcNow));
            }
        }
    }

    public static int ResolveEffectiveThreshold(string stableDeviceId, BatteryMonitorConfig config)
    {
        if (config.DeviceNotificationOverrides.TryGetValue(stableDeviceId, out var rule)
            && rule.LowBatteryThresholdOverride.HasValue)
        {
            return Math.Clamp(rule.LowBatteryThresholdOverride.Value, 5, 40);
        }

        return Math.Clamp(config.LowBatteryThresholdPercent, 5, 40);
    }

    private static bool ShouldEmit(
        WirelessNotificationKind kind,
        string stableDeviceId,
        BatteryMonitorConfig config,
        bool isGameActive)
    {
        if (!config.Enabled)
            return false;

        config.DeviceNotificationOverrides.TryGetValue(stableDeviceId, out var devRule);

        bool enabled = kind switch
        {
            WirelessNotificationKind.LowBattery => devRule?.LowBatteryAlertEnabled ?? config.LowBatteryAlertEnabled,
            WirelessNotificationKind.ChargeComplete => devRule?.ChargeCompleteAlertEnabled ?? config.ChargeCompleteAlertEnabled,
            WirelessNotificationKind.Disconnected => devRule?.DisconnectAlertEnabled ?? config.DisconnectAlertEnabled,
            WirelessNotificationKind.Connected => devRule?.ConnectAlertEnabled ?? config.ConnectAlertEnabled,
            _ => false
        };

        if (!enabled)
            return false;

        // During gaming, silence non-urgent alerts when configured (urgent low-battery alerts still show focus-safe)
        bool isUrgent = kind == WirelessNotificationKind.LowBattery;
        if (!isUrgent && isGameActive && config.SilenceNonUrgentDuringGaming)
            return false;

        return true;
    }

    private static WirelessSmartNotification BuildNotification(
        WirelessNotificationKind kind,
        WirelessDeviceState dev,
        bool isUrgent,
        DateTime utcNow) => new(
            Kind: kind,
            StableDeviceId: dev.StableDeviceId,
            DeviceDisplayName: dev.DisplayName,
            DeviceKind: dev.Kind,
            BatteryPercent: dev.BatteryPercent,
            IsUrgent: isUrgent,
            TimestampUtc: utcNow);

    public void Reset()
    {
        _tracked.Clear();
        _isSeeded = false;
    }

    private sealed class TrackedDevice
    {
        public required WirelessDeviceState LastState { get; set; }
        public bool IsCurrentlyConnected { get; set; }
        public DateTime? PendingDisconnectSinceUtc { get; set; }
        public bool WasObservedCharging { get; set; }
        public bool LowBatteryNotified { get; set; }
        public bool ChargeCompleteNotified { get; set; }
        public int? LastObservedBatteryPercent { get; set; }
    }
}

/// <summary>
/// Runtime background coordinator subscribing to <see cref="WirelessBatteryService.DeviceStatesUpdated"/>
/// and running a lightweight timer for 10-second disconnect confirmation even when minimized to System Tray.
/// </summary>
public sealed class WirelessSmartNotificationService : IDisposable
{
    private readonly ConfigService _configService;
    private readonly WirelessBatteryService _wirelessService;
    private readonly Func<bool> _isGameActiveProvider;
    private readonly WirelessSmartNotificationEngine _engine = new();
    private readonly object _sync = new();
    private Timer? _disconnectCheckTimer;
    private bool _disposed;

    public event EventHandler<WirelessSmartNotification>? NotificationRaised;

    public WirelessSmartNotificationService(
        ConfigService configService,
        WirelessBatteryService wirelessService,
        Func<bool> isGameActiveProvider)
    {
        _configService = configService;
        _wirelessService = wirelessService;
        _isGameActiveProvider = isGameActiveProvider;
    }

    public void Start()
    {
        _wirelessService.DeviceStatesUpdated += OnDeviceStatesUpdated;
        _disconnectCheckTimer ??= new Timer(
            _ => CheckPendingDisconnects(),
            null,
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(2));
    }

    private void OnDeviceStatesUpdated(object? sender, IReadOnlyList<WirelessDeviceState> states)
    {
        IReadOnlyList<WirelessSmartNotification> alerts;
        lock (_sync)
        {
            alerts = _engine.ProcessSnapshot(
                states,
                _configService.Current.Battery,
                _isGameActiveProvider(),
                DateTime.UtcNow);
        }

        foreach (var alert in alerts)
            NotificationRaised?.Invoke(this, alert);
    }

    private void CheckPendingDisconnects()
    {
        if (_disposed)
            return;

        IReadOnlyList<WirelessSmartNotification> alerts;
        lock (_sync)
        {
            alerts = _engine.EvaluatePendingDisconnects(
                _configService.Current.Battery,
                _isGameActiveProvider(),
                DateTime.UtcNow);
        }

        foreach (var alert in alerts)
            NotificationRaised?.Invoke(this, alert);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _wirelessService.DeviceStatesUpdated -= OnDeviceStatesUpdated;
        _disconnectCheckTimer?.Dispose();
        _disconnectCheckTimer = null;
    }
}
