using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class UsbHidWirelessBatteryTests
{
    [Fact]
    public void SupportedVidPids_IncludeAttackSharkX3AndEpomakerTh80Se()
    {
        Assert.True(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x1D57, 0xFA60));
        Assert.True(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x1D57, 0xFA65));
        Assert.True(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x3151, 0x4011));
        Assert.True(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x3151, 0x4015));
        Assert.False(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x0402, 0x3922)); // Thermalright LCD
        Assert.False(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x0B05, 0x19AF)); // ASUS AURA
    }

    [Fact]
    public void ParseHidPath_ExtractsVidPidAndInterfaceNumber()
    {
        const string epomakerPath = @"\\?\hid#vid_3151&pid_4011&mi_02#b&7f8d3d6&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        Assert.True(UsbHidWirelessBatteryProvider.TryParseVidPidFromHidPath(epomakerPath, out ushort vid, out ushort pid));
        Assert.Equal((ushort)0x3151, vid);
        Assert.Equal((ushort)0x4011, pid);
        Assert.Equal(2, UsbHidWirelessBatteryProvider.ExtractInterfaceNumber(epomakerPath));

        const string attackSharkPath = @"\\?\hid#vid_1d57&pid_fa60&mi_02&col03#b&73c2d84&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        Assert.True(UsbHidWirelessBatteryProvider.TryParseVidPidFromHidPath(attackSharkPath, out vid, out pid));
        Assert.Equal((ushort)0x1D57, vid);
        Assert.Equal((ushort)0xFA60, pid);
        Assert.Equal(2, UsbHidWirelessBatteryProvider.ExtractInterfaceNumber(attackSharkPath));
    }

    [Fact]
    public void TryParseXentaReport_DecodesAttackSharkX3OnBatteryAndCharging()
    {
        // Attack Shark X3 (model code 0x4D), on battery (0x01), 76%
        var onBattery = UsbHidWirelessBatteryProvider.TryParseXentaReport([0x03, 0x4D, 0x40, 0x01, 76]);
        Assert.NotNull(onBattery);
        Assert.True(onBattery.IsKnownModel);
        Assert.Equal("Attack Shark X3", onBattery.ModelName);
        Assert.Equal("Attack Shark", onBattery.BrandName);
        Assert.False(onBattery.IsOnExternalPower);
        Assert.Equal(76, onBattery.BatteryPercent);

        // Attack Shark X3 on dock / cable (state 0x02 / 0x03): charging with withheld frozen level
        var charging = UsbHidWirelessBatteryProvider.TryParseXentaReport([0x03, 0x4D, 0x40, 0x02, 76]);
        Assert.NotNull(charging);
        Assert.True(charging.IsOnExternalPower);
        Assert.Null(charging.BatteryPercent);

        // Level 0 on battery means not yet measured (never report fake 0%)
        var zeroUnmeasured = UsbHidWirelessBatteryProvider.TryParseXentaReport([0x03, 0x4D, 0x40, 0x01, 0]);
        Assert.NotNull(zeroUnmeasured);
        Assert.False(zeroUnmeasured.IsOnExternalPower);
        Assert.Null(zeroUnmeasured.BatteryPercent);

        // Out-of-range level (> 100) rejected
        Assert.Null(UsbHidWirelessBatteryProvider.TryParseXentaReport([0x03, 0x4D, 0x40, 0x01, 105]));
        // Non-battery report ID / frame type ignored
        Assert.Null(UsbHidWirelessBatteryProvider.TryParseXentaReport([0x02, 0x4D, 0x40, 0x01, 80]));
        Assert.Null(UsbHidWirelessBatteryProvider.TryParseXentaReport([0x03, 0x4D, 0x20, 0x01, 80]));
    }

    [Fact]
    public void TryParseXentaReport_DecodesTensScaleModelAndUnknownModelSafely()
    {
        // Model 0x10 (Attack Shark X6 / R1): tens scale (level 7 -> 70%)
        var tens = UsbHidWirelessBatteryProvider.TryParseXentaReport([0x03, 0x10, 0x40, 0x03, 7]);
        Assert.NotNull(tens);
        Assert.Equal(70, tens.BatteryPercent);
        Assert.False(tens.IsOnExternalPower);

        // Model 0x85 is shared across Attack Shark X3 and X6 revisions
        var sharedX3X6 = UsbHidWirelessBatteryProvider.TryParseXentaReport([0x03, 0x85, 0x40, 0x01, 68]);
        Assert.NotNull(sharedX3X6);
        Assert.Equal("Attack Shark X3 / X6", sharedX3X6.ModelName);
        Assert.Equal(68, sharedX3X6.BatteryPercent);

        // Unknown model code is surfaced without inventing a percentage
        var unknown = UsbHidWirelessBatteryProvider.TryParseXentaReport([0x03, 0xFE, 0x40, 0x01, 55]);
        Assert.NotNull(unknown);
        Assert.False(unknown.IsKnownModel);
        Assert.Null(unknown.BatteryPercent);
    }

    [Fact]
    public void XentaDeviceTracker_RequiresTwoAgreeingFrames_FiltersWakeSpurious100AndTimesOutToAsleep()
    {
        var tracker = new XentaDeviceTracker();
        var t0 = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

        // Wake-up spurious 100% frame -> online, model discovered, but NOT yet confirmed
        Assert.True(tracker.FeedReport([0x03, 0x4D, 0x40, 0x01, 100], t0));
        var s0 = tracker.Snapshot(t0);
        Assert.True(s0.IsOnline);
        Assert.Equal("Attack Shark X3", s0.ModelName);
        Assert.Null(s0.ConfirmedReading);

        // Second frame brings real level 64% (disagrees with 100%) -> still unconfirmed
        Assert.False(tracker.FeedReport([0x03, 0x4D, 0x40, 0x01, 64], t0.AddSeconds(2)));
        Assert.Null(tracker.Snapshot(t0.AddSeconds(2)).ConfirmedReading);

        // Third frame agrees at 64% -> confirmed and triggers push update
        Assert.True(tracker.FeedReport([0x03, 0x4D, 0x40, 0x01, 64], t0.AddSeconds(4)));
        var confirmed = tracker.Snapshot(t0.AddSeconds(4));
        Assert.NotNull(confirmed.ConfirmedReading);
        Assert.Equal(64, confirmed.ConfirmedReading!.BatteryPercent);
        Assert.Equal(64, confirmed.LastKnownBatteryPercent);

        // Duplicate identical 64% frame -> no redundant push update
        Assert.False(tracker.FeedReport([0x03, 0x4D, 0x40, 0x01, 64], t0.AddSeconds(6)));

        // Still awake at +14s after last frame
        Assert.False(tracker.EvaluateTimeout(t0.AddSeconds(20)));
        Assert.True(tracker.Snapshot(t0.AddSeconds(20)).IsOnline);

        // Asleep at +15s after last frame -> marks offline, clears live reading, preserves diagnostic lastKnown
        Assert.True(tracker.EvaluateTimeout(t0.AddSeconds(21)));
        var asleep = tracker.Snapshot(t0.AddSeconds(21));
        Assert.False(asleep.IsOnline);
        Assert.Null(asleep.ConfirmedReading);
        Assert.Equal(64, asleep.LastKnownBatteryPercent);
    }

    [Fact]
    public void BuildRongyuanStatusRequest_SetsReportIdOpcodeAndBit7Checksum()
    {
        var req = UsbHidWirelessBatteryProvider.BuildRongyuanStatusRequest(65);
        Assert.Equal(65, req.Length);
        Assert.Equal((byte)0x00, req[0]); // Report ID 0
        Assert.Equal((byte)0xF7, req[1]); // 0xF7 Status opcode
        Assert.Equal((byte)0x08, req[8]); // Bit7 checksum: 0xFF - 0xF7 = 0x08
    }

    [Fact]
    public void TryParseRongyuanStatusReply_DecodesKeyboardOnlineAsleepAndRejectsAllZero()
    {
        // All-zero reply rejected (receiver hasn't populated response yet)
        Assert.Null(UsbHidWirelessBatteryProvider.TryParseRongyuanStatusReply(new byte[65]));

        // Epomaker TH80 SE online at 85% (report ID 0 + 64 payload bytes)
        var onlineBuf = new byte[65];
        onlineBuf[0] = 0x00; // Report ID
        onlineBuf[1] = 0x00; // frame[0] canRead
        onlineBuf[2] = 85;   // frame[1] kbBattery
        onlineBuf[3] = 0;    // frame[2] mouseBattery
        onlineBuf[4] = 0;    // frame[3] kbOffline (0 = online)
        onlineBuf[5] = 1;    // frame[4] mouseOffline (1 = offline)
        onlineBuf[6] = 1;    // frame[5] canSend
        onlineBuf[7] = 1;    // frame[6] mask (1 = keyboard)

        var parsedOnline = UsbHidWirelessBatteryProvider.TryParseRongyuanStatusReply(onlineBuf);
        Assert.NotNull(parsedOnline);
        Assert.True(parsedOnline.KeyboardOnline);
        Assert.Equal(85, parsedOnline.KeyboardBatteryPercent);
        Assert.False(parsedOnline.MouseOnline);
        Assert.Null(parsedOnline.MouseBatteryPercent);
        Assert.Equal((byte)1, parsedOnline.DeviceMask);

        // Keyboard asleep / offline (frame[3] == 1): BatteryPercent must be null, never 0%
        var asleepBuf = new byte[65];
        asleepBuf[4] = 1; // kbOffline = 1
        asleepBuf[5] = 1; // mouseOffline = 1
        asleepBuf[6] = 1; // canSend = 1
        asleepBuf[7] = 1; // mask = keyboard

        var parsedAsleep = UsbHidWirelessBatteryProvider.TryParseRongyuanStatusReply(asleepBuf);
        Assert.NotNull(parsedAsleep);
        Assert.False(parsedAsleep.KeyboardOnline);
        Assert.Null(parsedAsleep.KeyboardBatteryPercent);
    }

    [Fact]
    public void WirelessDeviceCatalog_ListsAttackSharkX3AndEpomakerTh80SeWithoutCollisionAndPersistsAliases()
    {
        var cfg = new BatteryMonitorConfig { LowBatteryThresholdPercent = 20 };
        var now = DateTime.UtcNow;

        var raw = new List<WirelessDeviceRawObservation>
        {
            new(
                RawDeviceId: "xenta:1d57:fa60",
                OriginalName: "Attack Shark X3",
                Kind: WirelessDeviceKind.Mouse,
                ConnectionType: WirelessConnectionType.UsbHid,
                IsConnected: true,
                BatteryPercent: 74,
                ChargingState: WirelessChargingState.Discharging,
                Source: "USB-HID 2.4 GHz (Xenta)",
                HardwareId: @"USB\VID_1D57&PID_FA60",
                SerialOrMac: "xenta:1d57:fa60",
                Manufacturer: "Attack Shark",
                Model: "Attack Shark X3 (0x4D)"),
            new(
                RawDeviceId: "royuan:3151:4011:keyboard",
                OriginalName: "Epomaker / Royuan 2.4G Keyboard",
                Kind: WirelessDeviceKind.Keyboard,
                ConnectionType: WirelessConnectionType.UsbHid,
                IsConnected: true,
                BatteryPercent: 88,
                ChargingState: WirelessChargingState.Discharging,
                Source: "USB-HID 2.4 GHz (Royuan)",
                HardwareId: @"USB\VID_3151&PID_4011",
                SerialOrMac: "royuan:3151:4011:keyboard",
                Manufacturer: "Epomaker / Royuan",
                Model: "2.4G Receiver (3151:4011)")
        };

        var catalog = WirelessDeviceCatalog.BuildCatalog(raw, cfg, now);
        Assert.Equal(2, catalog.Count);

        var mouse = catalog.Single(d => d.Kind == WirelessDeviceKind.Mouse);
        var kb = catalog.Single(d => d.Kind == WirelessDeviceKind.Keyboard);

        Assert.NotEqual(mouse.StableDeviceId, kb.StableDeviceId);
        Assert.Equal("id:xenta-1d57-fa60", mouse.StableDeviceId);
        Assert.Equal("id:royuan-3151-4011-keyboard", kb.StableDeviceId);
        Assert.Equal(74, mouse.BatteryPercent);
        Assert.Equal(88, kb.BatteryPercent);
        Assert.Equal(WirelessSupportLevel.Full, mouse.SupportLevel);
        Assert.Equal(WirelessSupportLevel.Full, kb.SupportLevel);

        // User renames keyboard to "Epomaker TH80 SE" and alias persists
        WirelessDeviceCatalog.SetAlias(cfg, kb.StableDeviceId, "Epomaker TH80 SE");
        var renamed = WirelessDeviceCatalog.BuildCatalog(raw, cfg, now);
        Assert.Equal("Epomaker TH80 SE", renamed.Single(d => d.Kind == WirelessDeviceKind.Keyboard).DisplayName);
    }
}
