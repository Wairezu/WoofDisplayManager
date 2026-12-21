using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class WirelessSmartNotificationTests
{
    private static WirelessDeviceState MakeDevice(
        string id,
        string name,
        int? battery,
        WirelessChargingState charging = WirelessChargingState.Discharging,
        bool connected = true,
        string? alias = null) => new(
            StableDeviceId: id,
            OriginalName: name,
            CustomAlias: alias,
            Kind: WirelessDeviceKind.Mouse,
            ConnectionType: WirelessConnectionType.Ble,
            IsDetected: true,
            IsConnected: connected,
            BatteryPercent: battery,
            ChargingState: charging,
            SupportLevel: battery.HasValue && charging != WirelessChargingState.Unknown ? WirelessSupportLevel.Full : WirelessSupportLevel.Partial,
            IsLowBattery: battery is <= 20 && charging != WirelessChargingState.Charging && charging != WirelessChargingState.FullyCharged,
            EffectiveLowThresholdPercent: 20,
            Source: "BLE GATT",
            Manufacturer: "Logitech",
            Model: null,
            HardwareId: null,
            ContainerId: null,
            EstimatedRemainingMinutes: null,
            DiagnosticNotes: null,
            LastUpdatedUtc: DateTime.UtcNow);

    [Fact]
    public void BootSeeding_NeverFiresConnectedOrChargeComplete_WhenDeviceStartsAt100Percent()
    {
        var engine = new WirelessSmartNotificationEngine();
        var cfg = new BatteryMonitorConfig
        {
            Enabled = true,
            ConnectAlertEnabled = true,
            ChargeCompleteAlertEnabled = true
        };
        var t0 = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
        var fullMouse = MakeDevice("dev:1", "G Pro Wireless", 100, WirelessChargingState.FullyCharged);

        // First snapshot (boot seeding): MUST emit zero notifications
        var first = engine.ProcessSnapshot([fullMouse], cfg, isGameActive: false, t0);
        Assert.Empty(first);

        // Second snapshot still at 100% with no charging cycle observed: STILL zero ChargeComplete alerts
        var second = engine.ProcessSnapshot([fullMouse], cfg, isGameActive: false, t0.AddSeconds(30));
        Assert.Empty(second);
    }

    [Fact]
    public void LowBattery_RespectsPerDeviceOverride_AndHysteresisPlusFivePercentAntiSpam()
    {
        var engine = new WirelessSmartNotificationEngine();
        var cfg = new BatteryMonitorConfig
        {
            Enabled = true,
            LowBatteryThresholdPercent = 20,
            LowBatteryAlertEnabled = true
        };
        cfg.DeviceNotificationOverrides["dev:mouse"] = new WirelessDeviceNotificationRule
        {
            LowBatteryThresholdOverride = 25
        };

        var t0 = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);

        // Seed at 50%
        Assert.Empty(engine.ProcessSnapshot([MakeDevice("dev:mouse", "Mouse", 50, alias: "Mouse Gaming")], cfg, false, t0));

        // Drops to 24% (below per-device override 25%): fires using custom alias!
        var alert1 = engine.ProcessSnapshot([MakeDevice("dev:mouse", "Mouse", 24, alias: "Mouse Gaming")], cfg, false, t0.AddMinutes(1));
        Assert.Single(alert1);
        Assert.Equal(WirelessNotificationKind.LowBattery, alert1[0].Kind);
        Assert.Equal("Batteria scarica — Mouse Gaming", alert1[0].GetTitle("it"));
        Assert.Equal("La batteria del dispositivo è al 24%.", alert1[0].GetBody("it"));

        // Fluctuates to 23% and 28% (<= threshold+5 = 30%): MUST NOT re-fire (anti-spam hysteresis)
        Assert.Empty(engine.ProcessSnapshot([MakeDevice("dev:mouse", "Mouse", 23, alias: "Mouse Gaming")], cfg, false, t0.AddMinutes(2)));
        Assert.Empty(engine.ProcessSnapshot([MakeDevice("dev:mouse", "Mouse", 28, alias: "Mouse Gaming")], cfg, false, t0.AddMinutes(3)));
        Assert.Empty(engine.ProcessSnapshot([MakeDevice("dev:mouse", "Mouse", 22, alias: "Mouse Gaming")], cfg, false, t0.AddMinutes(4)));

        // Rises above threshold+5 (31%), then drops back to 24%: re-armed and fires again!
        Assert.Empty(engine.ProcessSnapshot([MakeDevice("dev:mouse", "Mouse", 31, alias: "Mouse Gaming")], cfg, false, t0.AddMinutes(5)));
        var alert2 = engine.ProcessSnapshot([MakeDevice("dev:mouse", "Mouse", 24, alias: "Mouse Gaming")], cfg, false, t0.AddMinutes(6));
        Assert.Single(alert2);
        Assert.Equal(WirelessNotificationKind.LowBattery, alert2[0].Kind);
    }

    [Fact]
    public void ChargeComplete_FiresOnlyAfterObservedChargingCycle()
    {
        var engine = new WirelessSmartNotificationEngine();
        var cfg = new BatteryMonitorConfig { Enabled = true, ChargeCompleteAlertEnabled = true };
        var t0 = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);

        // Seed at 85% discharging
        Assert.Empty(engine.ProcessSnapshot([MakeDevice("dev:hs", "Headset", 85, WirelessChargingState.Discharging)], cfg, false, t0));

        // Observed charging at 92%
        Assert.Empty(engine.ProcessSnapshot([MakeDevice("dev:hs", "Headset", 92, WirelessChargingState.Charging)], cfg, false, t0.AddMinutes(1)));

        // Reaches 100% FullyCharged -> fires ChargeComplete once!
        var done = engine.ProcessSnapshot([MakeDevice("dev:hs", "Headset", 100, WirelessChargingState.FullyCharged)], cfg, false, t0.AddMinutes(5));
        Assert.Single(done);
        Assert.Equal(WirelessNotificationKind.ChargeComplete, done[0].Kind);
        Assert.Equal("Ricarica completata — Headset", done[0].GetTitle("it"));

        // Stays at 100% -> does NOT spam
        Assert.Empty(engine.ProcessSnapshot([MakeDevice("dev:hs", "Headset", 100, WirelessChargingState.FullyCharged)], cfg, false, t0.AddMinutes(6)));
    }

    [Fact]
    public void Disconnect_Waits10SecondConfirmation_AndCancelsOnQuickReconnect()
    {
        var engine = new WirelessSmartNotificationEngine(TimeSpan.FromSeconds(10));
        var cfg = new BatteryMonitorConfig { Enabled = true, DisconnectAlertEnabled = true };
        var t0 = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
        var dev = MakeDevice("dev:pad", "Xbox Pad", 70);

        // Seed connected
        Assert.Empty(engine.ProcessSnapshot([dev], cfg, false, t0));

        // Disappears at t0 + 1s -> enters PendingDisconnect (NO immediate alert)
        Assert.Empty(engine.ProcessSnapshot([], cfg, false, t0.AddSeconds(1)));
        Assert.Empty(engine.EvaluatePendingDisconnects(cfg, false, t0.AddSeconds(7)));

        // Reconnects at t0 + 8s (< 10s grace) -> cancels disconnect cleanly!
        Assert.Empty(engine.ProcessSnapshot([dev], cfg, false, t0.AddSeconds(8)));
        Assert.Empty(engine.EvaluatePendingDisconnects(cfg, false, t0.AddSeconds(25)));

        // Disappears again at t0 + 30s and stays gone for >= 10s -> fires Disconnected!
        Assert.Empty(engine.ProcessSnapshot([], cfg, false, t0.AddSeconds(30)));
        var disc = engine.EvaluatePendingDisconnects(cfg, false, t0.AddSeconds(41));
        Assert.Single(disc);
        Assert.Equal(WirelessNotificationKind.Disconnected, disc[0].Kind);
        Assert.Equal("Dispositivo disconnesso — Xbox Pad", disc[0].GetTitle("it"));
    }

    [Fact]
    public void GamingMode_SilencesNonUrgentAlerts_WhileAllowingUrgentLowBattery()
    {
        var engine = new WirelessSmartNotificationEngine();
        var cfg = new BatteryMonitorConfig
        {
            Enabled = true,
            LowBatteryAlertEnabled = true,
            ConnectAlertEnabled = true,
            ChargeCompleteAlertEnabled = true,
            SilenceNonUrgentDuringGaming = true
        };
        var t0 = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);

        // Seed empty
        Assert.Empty(engine.ProcessSnapshot([], cfg, isGameActive: true, t0));

        // New device connects during game with 15% battery:
        // - Connected (non-urgent) MUST be silenced during gaming
        // - LowBattery (urgent) MUST still be raised
        var alerts = engine.ProcessSnapshot([MakeDevice("dev:new", "Controller", 15)], cfg, isGameActive: true, t0.AddSeconds(5));
        Assert.Single(alerts);
        Assert.Equal(WirelessNotificationKind.LowBattery, alerts[0].Kind);
        Assert.True(alerts[0].IsUrgent);
    }
}
