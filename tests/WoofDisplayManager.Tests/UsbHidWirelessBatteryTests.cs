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

    [Fact]
    public void GameSirSupportedVidPids_IncludeIdleDongleAndActiveModels()
    {
        Assert.True(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x3537, 0x2106)); // Idle Nova dongle
        Assert.True(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x3537, 0x1098)); // Nova 2 Lite 2.4G
        Assert.True(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x3537, 0x1040)); // Nova Lite 2.4G
        Assert.True(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x3537, 0x100F)); // Nova USB cable
        Assert.True(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x3537, 0x100B)); // Cyclone 2
        Assert.True(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x3537, 0x10ED)); // Cyclone 3
        Assert.True(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x3537, 0x1022)); // G7 Pro
        Assert.True(UsbHidWirelessBatteryProvider.IsSupportedHidVidPid(0x3537, 0x103E)); // Sapjoy
        Assert.False(GameSirHidBatteryProtocol.IsSupportedVidPid(0x3537, 0x9999));
        Assert.False(GameSirHidBatteryProtocol.IsSupportedVidPid(0x045E, 0x028E));
        Assert.Equal(WirelessDeviceKind.Controller, WirelessBatteryService.InferDeviceKind("GameSir Nova"));
    }

    [Fact]
    public void GameSirProtocol_MatchesCollectionsAndBuildsReadOnlyQueries()
    {
        Assert.True(GameSirHidBatteryProtocol.MatchesCollection(GameSirProtocolKind.Nova, 0xFF7A, 0x0001, 65, 65));
        Assert.False(GameSirHidBatteryProtocol.MatchesCollection(GameSirProtocolKind.Nova, 0x0001, 0x0005, 65, 65));
        Assert.True(GameSirHidBatteryProtocol.MatchesCollection(GameSirProtocolKind.Cyclone2, 0xFFF0, 0x0040, 64, 64));
        Assert.False(GameSirHidBatteryProtocol.MatchesCollection(GameSirProtocolKind.Cyclone2, 0xFFF0, 0x0001, 64, 64));
        Assert.True(GameSirHidBatteryProtocol.MatchesCollection(GameSirProtocolKind.Sapjoy, 0xFFA0, 0x0001, 64, 64));

        var novaQuery = GameSirHidBatteryProtocol.BuildQueryReport(GameSirProtocolKind.Nova, 65);
        Assert.Equal(65, novaQuery.Length);
        Assert.Equal(new byte[] { 0x00, 0x01, 0x01 }, novaQuery[..3]);

        var cyc3Query = GameSirHidBatteryProtocol.BuildQueryReport(GameSirProtocolKind.Cyclone3, 65);
        Assert.Equal(new byte[] { 0x00, 0x20, 0x00, 0x04, 0x24 }, cyc3Query[..5]);

        var cyc2Query = GameSirHidBatteryProtocol.BuildQueryReport(GameSirProtocolKind.Cyclone2, 64);
        Assert.Equal(new byte[] { 0x0F, 0x03 }, cyc2Query[..2]);

        var g7Query = GameSirHidBatteryProtocol.BuildQueryReport(GameSirProtocolKind.G7Pro, 64);
        Assert.Equal(new byte[] { 0x0F, 0xF2 }, g7Query[..2]);

        var sapjoyQuery = GameSirHidBatteryProtocol.BuildQueryReport(GameSirProtocolKind.Sapjoy, 64);
        Assert.Equal(new byte[] { 0x07, 0x03, 0x0A, 0x01 }, sapjoyQuery[..4]);
    }

    [Fact]
    public void GameSirProtocol_TryParseReply_DecodesNovaAndRejectsUnsolicitedOrInvalidFrames()
    {
        // Win32 ReadFile prepends 0x00 Report ID for unnumbered 0xFF7A collection
        var novaOnBattery = new byte[65];
        novaOnBattery[0] = 0x00;
        novaOnBattery[1] = 0x01; // frame[0]
        novaOnBattery[19] = 74;  // frame[18] = 74%

        var parsed = GameSirHidBatteryProtocol.TryParseReply(GameSirProtocolKind.Nova, novaOnBattery);
        Assert.NotNull(parsed);
        Assert.Equal(74, parsed.BatteryPercent);
        Assert.False(parsed.IsCharging);

        // 0xFF means charging with level withheld by firmware
        var novaCharging = new byte[65];
        novaCharging[0] = 0x00;
        novaCharging[1] = 0x01;
        novaCharging[19] = 0xFF;

        var parsedCharging = GameSirHidBatteryProtocol.TryParseReply(GameSirProtocolKind.Nova, novaCharging);
        Assert.NotNull(parsedCharging);
        Assert.Null(parsedCharging.BatteryPercent);
        Assert.True(parsedCharging.IsCharging);

        // Unsolicited F4 00 frame is ignored
        var unsolicited = new byte[65];
        unsolicited[0] = 0x00;
        unsolicited[1] = 0xF4;
        unsolicited[2] = 0x00;
        Assert.Null(GameSirHidBatteryProtocol.TryParseReply(GameSirProtocolKind.Nova, unsolicited));

        // Out-of-range (>100 and != 0xFF) rejected
        var invalid = new byte[65];
        invalid[0] = 0x00;
        invalid[1] = 0x01;
        invalid[19] = 120;
        Assert.Null(GameSirHidBatteryProtocol.TryParseReply(GameSirProtocolKind.Nova, invalid));

        // NovaBit7 (Nova Vision / T3XS): bit 7 = charging, low 7 bits = percent
        var bit7 = new byte[65];
        bit7[0] = 0x00;
        bit7[1] = 0x01;
        bit7[19] = 0x80 | 65;
        var parsedBit7 = GameSirHidBatteryProtocol.TryParseReply(GameSirProtocolKind.NovaBit7, bit7);
        Assert.NotNull(parsedBit7);
        Assert.Equal(65, parsedBit7.BatteryPercent);
        Assert.True(parsedBit7.IsCharging);
    }

    [Fact]
    public void GameSirProtocol_TryParseReply_DecodesCyclone2G7ProCyclone3AndSapjoy()
    {
        // Cyclone 2: numbered report ID 0x12, [35]=charging, [36]=percent
        var cyc2 = new byte[64];
        cyc2[0] = 0x12;
        cyc2[35] = 1;
        cyc2[36] = 88;
        var parsedCyc2 = GameSirHidBatteryProtocol.TryParseReply(GameSirProtocolKind.Cyclone2, cyc2);
        Assert.NotNull(parsedCyc2);
        Assert.Equal(88, parsedCyc2.BatteryPercent);
        Assert.True(parsedCyc2.IsCharging);

        // G7 Pro unpaired all-zero payload after 0x12 must be rejected
        var g7Unpaired = new byte[64];
        g7Unpaired[0] = 0x12;
        Assert.Null(GameSirHidBatteryProtocol.TryParseReply(GameSirProtocolKind.G7Pro, g7Unpaired));

        // G7 Pro paired valid reply
        var g7Paired = new byte[64];
        g7Paired[0] = 0x12;
        g7Paired[35] = 0x00;
        g7Paired[36] = 63;
        var parsedG7 = GameSirHidBatteryProtocol.TryParseReply(GameSirProtocolKind.G7Pro, g7Paired);
        Assert.NotNull(parsedG7);
        Assert.Equal(63, parsedG7.BatteryPercent);
        Assert.False(parsedG7.IsCharging);

        // Cyclone 3: unnumbered 0x00 + [20, 00, 23, ... [21]=55, [22]=1]
        var cyc3 = new byte[65];
        cyc3[0] = 0x00;
        cyc3[1] = 0x20;
        cyc3[2] = 0x00;
        cyc3[3] = 0x23;
        cyc3[22] = 55; // frame[21]
        cyc3[23] = 1;  // frame[22]
        var parsedCyc3 = GameSirHidBatteryProtocol.TryParseReply(GameSirProtocolKind.Cyclone3, cyc3);
        Assert.NotNull(parsedCyc3);
        Assert.Equal(55, parsedCyc3.BatteryPercent);
        Assert.True(parsedCyc3.IsCharging);

        // Sapjoy: numbered report ID 0x06, len=0x0E, cmd=[0x0A, 0x01], addr=[7..12], bat=[13]
        var sapjoy = new byte[64];
        sapjoy[0] = 0x06;
        sapjoy[1] = 0x0E;
        sapjoy[2] = 0x0A;
        sapjoy[3] = 0x01;
        sapjoy[7] = 0xAA;
        sapjoy[8] = 0xBB;
        sapjoy[9] = 0xCC;
        sapjoy[10] = 0x11;
        sapjoy[11] = 0x22;
        sapjoy[12] = 0x33;
        sapjoy[13] = 91;
        var parsedSapjoy = GameSirHidBatteryProtocol.TryParseReply(GameSirProtocolKind.Sapjoy, sapjoy);
        Assert.NotNull(parsedSapjoy);
        Assert.Equal(91, parsedSapjoy.BatteryPercent);
        Assert.False(parsedSapjoy.IsCharging);
        Assert.Equal("sapjoy:AABBCC112233", parsedSapjoy.DeviceIdentity);
    }

    [Fact]
    public void XInputDeduplication_SuppressesExactGameSirVidAndSingleSpoofedXbox360SlotOnly()
    {
        var claimedVids = new HashSet<ushort> { GameSirHidBatteryProtocol.VendorId };

        // Exact VID match (0x3537) is suppressed and consumes the GameSir slot budget
        int budget = 1;
        Assert.True(WirelessBatteryService.ShouldSuppressXInputSlot(
            isWiredXInput: true, hasVidPid: true, vid: 0x3537, pid: 0x1098, claimedVids, ref budget));
        Assert.Equal(0, budget);

        // Spoofed wired Xbox 360 (045E:028E) is suppressed once when a GameSir pad is connected via USB-HID
        int spoofBudget = 1;
        Assert.True(WirelessBatteryService.ShouldSuppressXInputSlot(
            isWiredXInput: true, hasVidPid: true, vid: 0x045E, pid: 0x028E, claimedVids, ref spoofBudget));
        Assert.Equal(0, spoofBudget);

        // A second wired Xbox 360 controller is NOT suppressed once the 1-to-1 budget is spent
        Assert.False(WirelessBatteryService.ShouldSuppressXInputSlot(
            isWiredXInput: true, hasVidPid: true, vid: 0x045E, pid: 0x028E, claimedVids, ref spoofBudget));

        // Official wireless Xbox pad (isWiredXInput == false) is NEVER suppressed by spoof budget
        int wirelessBudget = 1;
        Assert.False(WirelessBatteryService.ShouldSuppressXInputSlot(
            isWiredXInput: false, hasVidPid: true, vid: 0x045E, pid: 0x028E, claimedVids, ref wirelessBudget));
        Assert.Equal(1, wirelessBudget);

        // When no GameSir pad is connected (idle dongle -> empty claimedVids, budget 0), wired Xbox 360 stays visible
        int zeroBudget = 0;
        Assert.False(WirelessBatteryService.ShouldSuppressXInputSlot(
            isWiredXInput: true, hasVidPid: true, vid: 0x045E, pid: 0x028E, new HashSet<ushort>(), ref zeroBudget));
    }

    [Fact]
    public void WirelessDeviceCatalog_KeepsStableIdAndAliasAcrossGameSirIdleDongleAndActivePad()
    {
        var cfg = new BatteryMonitorConfig { LowBatteryThresholdPercent = 20 };
        var now = DateTime.UtcNow;

        var idleObs = new List<WirelessDeviceRawObservation>
        {
            new(
                RawDeviceId: "gamesir:3537:nova",
                OriginalName: "GameSir Nova",
                Kind: WirelessDeviceKind.Controller,
                ConnectionType: WirelessConnectionType.UsbHid,
                IsConnected: false,
                BatteryPercent: null,
                ChargingState: WirelessChargingState.Unknown,
                Source: "USB-HID 2.4 GHz (GameSir)",
                HardwareId: @"USB\VID_3537&PID_2106",
                SerialOrMac: "gamesir:3537:nova",
                Manufacturer: "GameSir",
                Model: "GameSir Nova Dongle (2106)")
        };

        var idleCatalog = WirelessDeviceCatalog.BuildCatalog(idleObs, cfg, now);
        var idlePad = Assert.Single(idleCatalog);
        Assert.Equal("id:gamesir-3537-nova", idlePad.StableDeviceId);
        Assert.False(idlePad.IsConnected);

        WirelessDeviceCatalog.SetAlias(cfg, idlePad.StableDeviceId, "GameSir Nova 2 Lite");

        var activeObs = new List<WirelessDeviceRawObservation>
        {
            new(
                RawDeviceId: "gamesir:3537:nova",
                OriginalName: "GameSir Nova",
                Kind: WirelessDeviceKind.Controller,
                ConnectionType: WirelessConnectionType.UsbHid,
                IsConnected: true,
                BatteryPercent: 82,
                ChargingState: WirelessChargingState.Discharging,
                Source: "USB-HID 2.4 GHz (GameSir)",
                HardwareId: @"USB\VID_3537&PID_1098",
                SerialOrMac: "gamesir:3537:nova",
                Manufacturer: "GameSir",
                Model: "GameSir Nova (1098)")
        };

        var activeCatalog = WirelessDeviceCatalog.BuildCatalog(activeObs, cfg, now);
        var activePad = Assert.Single(activeCatalog);
        Assert.Equal(idlePad.StableDeviceId, activePad.StableDeviceId);
        Assert.Equal("GameSir Nova 2 Lite", activePad.DisplayName);
        Assert.True(activePad.IsConnected);
        Assert.Equal(82, activePad.BatteryPercent);
        Assert.Equal(WirelessSupportLevel.Full, activePad.SupportLevel);
    }
}
