using System.Buffers.Binary;
using WoofDisplayManager.Core.Argb;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class OpenRgbAndStartupTests
{
    [Fact]
    public void OpenRgbSdkClient_BuildsValidUpdateLedsPacket()
    {
        Rgb24[] colors = [new(255, 0, 128), new(16, 200, 64)];
        byte[] packet = new byte[128];

        int len = OpenRgbSdkClient.BuildUpdateLedsPacket(packet, deviceIndex: 2, colors);

        // 16 header + 4 data_size + 2 led_count + 2 * 4 RGBX = 30 bytes
        Assert.Equal(30, len);
        Assert.Equal((byte)'O', packet[0]);
        Assert.Equal((byte)'R', packet[1]);
        Assert.Equal((byte)'G', packet[2]);
        Assert.Equal((byte)'B', packet[3]);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(4, 4)));
        Assert.Equal(OpenRgbSdkClient.PacketUpdateLeds, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(8, 4)));
        Assert.Equal(14u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(12, 4)));

        // Payload check
        Assert.Equal(14u, BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(16, 4)));
        Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(20, 2)));
        Assert.Equal(255, packet[22]);
        Assert.Equal(0, packet[23]);
        Assert.Equal(128, packet[24]);
        Assert.Equal(16, packet[26]);
        Assert.Equal(200, packet[27]);
        Assert.Equal(64, packet[28]);
    }

    [Fact]
    public void ArgbEffectEngine_TemperatureReactiveTransitionsFromBlueToRed()
    {
        var cold = ArgbEffectEngine.ComputeThermalColor(30f, 35f, 60f, 80f);
        var hot = ArgbEffectEngine.ComputeThermalColor(85f, 35f, 60f, 80f);

        Assert.True(cold.B > cold.R + 150, $"Expected blue at cold temp, got {cold}");
        Assert.True(hot.R > hot.B + 150, $"Expected red at hot temp, got {hot}");
    }

    [Fact]
    public void ArgbEffectEngine_MusicSyncSmoothlyInterpolatesTowardTargetColor()
    {
        var engine = new ArgbEffectEngine();
        var c1 = engine.ComputeBaseColor(ArgbEffectMode.MusicSync, "#000000", 100, 50, 40f, 35f, 60f, 80f, "#0000FF", 0.0, 0.05);
        Assert.Equal(new Rgb24(0, 0, 255), c1);

        // Switch dominant album art color to pure red; after small dt it should interpolate smoothly (not snap)
        var c2 = engine.ComputeBaseColor(ArgbEffectMode.MusicSync, "#000000", 100, 50, 40f, 35f, 60f, 80f, "#FF0000", 0.05, 0.05);
        Assert.True(c2.R > 0 && c2.R < 255, $"Expected smooth transition R, got {c2}");
        Assert.True(c2.B > 0 && c2.B < 255, $"Expected smooth transition B, got {c2}");
    }

    [Fact]
    public void StartupTaskService_BuildsElevatedMinimizedTaskXml()
    {
        string xml = StartupTaskService.BuildTaskXml(@"C:\Program Files\WoofDisplayManager\WoofDisplayManager.exe", startMinimized: true, userId: @"PC\User");

        Assert.Contains("<RunLevel>HighestAvailable</RunLevel>", xml);
        Assert.Contains("<LogonTrigger>", xml);
        Assert.Contains("<Arguments>--minimized</Arguments>", xml);
        Assert.Contains(@"WoofDisplayManager.exe", xml);
    }

    [Fact]
    public void OpenRgbSdkClient_ParsesDirectModeAndBuildsUpdateModePacket()
    {
        // Build a synthetic OpenRGB Protocol v3 ControllerData payload with 2 modes:
        // Mode 0 = "Rainbow" (currently active), Mode 1 = "Direct"
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true);

        void WriteStr(string s)
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(s + "\0");
            bw.Write((ushort)bytes.Length);
            bw.Write(bytes);
        }

        void WriteModeV3(string name, uint value)
        {
            WriteStr(name);
            bw.Write(value);   // value
            bw.Write(0x1Fu);   // flags
            bw.Write(0u);      // speed_min
            bw.Write(100u);    // speed_max
            bw.Write(0u);      // brightness_min (v3)
            bw.Write(100u);    // brightness_max (v3)
            bw.Write(0u);      // colors_min
            bw.Write(0u);      // colors_max
            bw.Write(50u);     // speed
            bw.Write(100u);    // brightness (v3)
            bw.Write(0u);      // direction
            bw.Write(1u);      // color_mode (PER_LED)
            bw.Write((ushort)0); // num_colors
        }

        bw.Write(0u); // data_size placeholder
        bw.Write(0u); // devType = Motherboard
        WriteStr("ASUS TUF GAMING X670E-PLUS");
        WriteStr("ASUS");       // vendor (v1+)
        WriteStr("Aura USB");   // description
        WriteStr("1.0");        // version
        WriteStr("SN123");      // serial
        WriteStr("HID");        // location
        bw.Write((ushort)2);    // numModes
        bw.Write(0u);           // activeMode = 0 ("Rainbow")
        WriteModeV3("Rainbow", 1);
        WriteModeV3("Direct", 0);
        bw.Write((ushort)0);    // numZones
        bw.Write((ushort)24);   // numLeds
        bw.Flush();

        byte[] payload = ms.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), (uint)payload.Length);

        var dev = OpenRgbSdkClient.ParseControllerData(0, payload, protoVersion: 3);
        Assert.NotNull(dev);
        Assert.Equal("ASUS TUF GAMING X670E-PLUS", dev.Name);
        Assert.Equal(24, dev.LedCount);
        Assert.Equal(1, dev.DirectModeIndex);
        Assert.Equal(0, dev.ActiveModeIndex);
        Assert.Equal("Rainbow", dev.ActiveModeName);
        Assert.False(dev.IsDirectModeActive);
        Assert.NotNull(dev.DirectModeRawBytes);
        Assert.True(dev.DirectModeRawBytes!.Length > 10);

        byte[] pkt = new byte[256];
        int len = OpenRgbSdkClient.BuildUpdateModePacket(pkt, deviceIndex: 0, dev.DirectModeIndex, dev.DirectModeRawBytes);
        Assert.Equal(OpenRgbSdkClient.HeaderSize + 8 + dev.DirectModeRawBytes.Length, len);
        Assert.Equal(1101u, OpenRgbSdkClient.PacketUpdateMode);
        Assert.Equal(1100u, OpenRgbSdkClient.PacketSetCustomMode);
        Assert.Equal(OpenRgbSdkClient.PacketUpdateMode, BinaryPrimitives.ReadUInt32LittleEndian(pkt.AsSpan(8, 4)));
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(pkt.AsSpan(20, 4)));
    }

    [Theory]
    [InlineData(3u)]
    [InlineData(4u)]
    [InlineData(5u)]
    public void OpenRgbSdkClient_ParsesMultiZone120LedMotherboard_AndBuildsSetCustomMode1100AndUpdateLeds1050(uint protoVersion)
    {
        // Synthetic ASUS TUF GAMING X670E-PLUS with 3 ARGB header zones × 40 LEDs = 120 LEDs
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true);

        void WriteStr(string s)
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(s + "\0");
            bw.Write((ushort)bytes.Length);
            bw.Write(bytes);
        }

        void WriteMode(string name, uint value)
        {
            WriteStr(name);
            bw.Write(value);
            bw.Write(0x1Fu);
            bw.Write(0u);
            bw.Write(100u);
            if (protoVersion >= 3)
            {
                bw.Write(0u);   // brightness_min
                bw.Write(100u); // brightness_max
            }
            bw.Write(0u);
            bw.Write(0u);
            bw.Write(50u);
            if (protoVersion >= 3)
                bw.Write(100u); // brightness
            bw.Write(0u);
            bw.Write(1u);
            bw.Write((ushort)0);
        }

        void WriteZone(string name, uint ledCount, bool includeMatrix)
        {
            WriteStr(name);
            bw.Write(1u); // ZONE_TYPE_LINEAR
            bw.Write(0u);
            bw.Write(120u);
            bw.Write(ledCount);
            if (includeMatrix)
            {
                // 2x2 matrix = 8 (h,w) + 4*4 = 24 bytes
                bw.Write((ushort)24);
                bw.Write(2u);
                bw.Write(2u);
                bw.Write(0u); bw.Write(1u); bw.Write(2u); bw.Write(3u);
            }
            else
            {
                bw.Write((ushort)0);
            }

            if (protoVersion >= 4)
            {
                bw.Write((ushort)1); // 1 segment
                WriteStr($"{name} Seg 1");
                bw.Write(1u);
                bw.Write(0u);
                bw.Write(ledCount);
            }

            if (protoVersion >= 5)
            {
                bw.Write(0u); // zone_flags
            }
        }

        bw.Write(0u); // data_size placeholder
        bw.Write(0u); // Motherboard
        WriteStr("ASUS TUF GAMING X670E-PLUS");
        WriteStr("ASUS");
        WriteStr("ASUS Aura USB Device");
        WriteStr("AULA3-6K75-0207");
        WriteStr("987654321");
        WriteStr("HID");
        bw.Write((ushort)2);
        bw.Write(0u); // active = Rainbow
        WriteMode("Rainbow", 1);
        WriteMode("Direct", 0);

        bw.Write((ushort)3); // 3 ARGB zones × 40 LEDs = 120 LEDs
        WriteZone("Aura Addressable 1", 40, includeMatrix: false);
        WriteZone("Aura Addressable 2", 40, includeMatrix: true);
        WriteZone("Aura Addressable 3", 40, includeMatrix: false);

        bw.Write((ushort)120); // num_leds = 120
        for (int i = 0; i < 120; i++)
        {
            WriteStr($"LED {i}");
            bw.Write((uint)i);
        }
        bw.Write((ushort)120); // num_colors
        for (int i = 0; i < 120; i++)
            bw.Write(0u);
        bw.Flush();

        byte[] payload = ms.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), (uint)payload.Length);

        var dev = OpenRgbSdkClient.ParseControllerData(deviceIndex: 0, payload, protoVersion);
        Assert.NotNull(dev);
        Assert.Equal("[#0] ASUS TUF GAMING X670E-PLUS", dev.IndexedDisplayName);
        Assert.Equal(120, dev.LedCount);
        Assert.Equal(3, dev.ZoneCount);
        Assert.Equal(1, dev.DirectModeIndex);
        Assert.Equal("Rainbow", dev.ActiveModeName);
        Assert.False(dev.IsDirectModeActive);

        // Verify NET_PACKET_ID_RGBCONTROLLER_SETCUSTOMMODE (1100) with empty payload (16 bytes)
        byte[] customPkt = new byte[32];
        int customLen = OpenRgbSdkClient.BuildSetCustomModePacket(customPkt, deviceIndex: 0);
        Assert.Equal(16, customLen);
        Assert.Equal(1100u, BinaryPrimitives.ReadUInt32LittleEndian(customPkt.AsSpan(8, 4)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(customPkt.AsSpan(12, 4)));

        // Verify NET_PACKET_ID_RGBCONTROLLER_UPDATELEDS (1050) for all 120 LEDs
        var colors = new Rgb24[120];
        Array.Fill(colors, new Rgb24(0xF4, 0xF7, 0x38));
        byte[] ledPkt = new byte[1024];
        int ledLen = OpenRgbSdkClient.BuildUpdateLedsPacket(ledPkt, deviceIndex: 0, colors);
        Assert.Equal(16 + 4 + 2 + 120 * 4, ledLen);
        Assert.Equal(1050u, BinaryPrimitives.ReadUInt32LittleEndian(ledPkt.AsSpan(8, 4)));
        Assert.Equal((ushort)120, BinaryPrimitives.ReadUInt16LittleEndian(ledPkt.AsSpan(20, 2)));
        Assert.Equal(0xF4, ledPkt[22]);
        Assert.Equal(0xF7, ledPkt[23]);
        Assert.Equal(0x38, ledPkt[24]);
    }

    [Fact]
    public void OpenRgbDiagnosticsService_DetectsDynamicLightingAndConflictingProcesses()
    {
        var report = OpenRgbDiagnosticsService.EvaluateDiagnostics(
            dynamicLightingEnabled: true,
            runningProcessNames: ["explorer", "LightingService", "ArmouryCrate.exe", "ArmourySwAgent", "iCUE", "SignalRGB", "lghub_agent", "RazerSynapse"]);

        Assert.True(report.IsWindowsDynamicLightingEnabled);
        Assert.True(report.HasAnyWarning);
        Assert.Contains("LightingService", report.ConflictingProcesses);
        Assert.Contains("ArmouryCrate", report.ConflictingProcesses);
        Assert.Contains("iCUE", report.ConflictingProcesses);
        Assert.Contains("SignalRGB", report.ConflictingProcesses);
        Assert.Contains("LGHUB", report.ConflictingProcesses);
        Assert.Contains("RazerSynapse", report.ConflictingProcesses);
        Assert.Equal(6, report.ConflictingProcesses.Count);

        var clean = OpenRgbDiagnosticsService.EvaluateDiagnostics(false, ["explorer", "OpenRGB", "WoofDisplayManager"]);
        Assert.False(clean.HasAnyWarning);
        Assert.Empty(clean.ConflictingProcesses);
    }

    [Fact]
    public void OpenRgbSdkClient_BuildResizeZonePacket_EncodesCorrectHeaderAndPayload()
    {
        byte[] pkt = new byte[32];
        int len = OpenRgbSdkClient.BuildResizeZonePacket(pkt, deviceIndex: 2, zoneIndex: 1, newSize: 40);

        Assert.Equal(24, len);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(pkt.AsSpan(4, 4)));
        Assert.Equal(OpenRgbSdkClient.PacketResizeZone, BinaryPrimitives.ReadUInt32LittleEndian(pkt.AsSpan(8, 4)));
        Assert.Equal(8u, BinaryPrimitives.ReadUInt32LittleEndian(pkt.AsSpan(12, 4)));
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(pkt.AsSpan(16, 4)));
        Assert.Equal(40, BinaryPrimitives.ReadInt32LittleEndian(pkt.AsSpan(20, 4)));
    }

    [Fact]
    public async Task OpenRgbService_PostBootResync_DetectsLateMotherboardControllerAndAppliesSavedColor()
    {
        string tempCfg = Path.Combine(Path.GetTempPath(), $"woof_orgb_resync_{Guid.NewGuid():N}", "config.json");
        try
        {
            var cfg = new ConfigService(tempCfg);
            cfg.Update(c =>
            {
                c.Argb.Enabled = true;
                c.Argb.GlobalSync = true;
                c.Argb.GlobalEffect = ArgbEffectMode.Static;
                c.Argb.StaticColorHex = "#F4F738";
                c.Argb.BrightnessPercent = 100;
            });

            var fakeClient = new FakeBootOpenRgbClient();
            using var svc = new OpenRgbService(cfg, () => HardwareSnapshot.Empty, () => MediaSnapshot.Empty, fakeClient);

            // Simulate initial post-boot connect when ONLY 2 RAM sticks are enumerated
            await fakeClient.ConnectAsync("127.0.0.1", 6742);
            bool initialResync = await svc.CheckAndResyncControllersAsync(forceRefresh: true);
            Assert.True(initialResync);
            Assert.Equal(2, svc.Devices.Count);

            // 6 seconds after boot, ASUS TUF GAMING X670E-PLUS (120 LEDs, initially Rainbow) finishes enumerating!
            fakeClient.AddLateMotherboardController();

            // Next re-sync check detects count 2 -> 3, refreshes & forces Direct on all, and pushes #F4F738 to all 3 devices
            bool lateResync = await svc.CheckAndResyncControllersAsync();
            Assert.True(lateResync);
            Assert.Equal(3, svc.Devices.Count);
            Assert.Contains(svc.Devices, d => d.Name == "ASUS TUF GAMING X670E-PLUS" && d.IsDirectModeActive && d.LedCount == 120);
            Assert.True(fakeClient.RefreshForceDirectCalls >= 2);
            Assert.True(fakeClient.UpdatedLedCountsByDevice.TryGetValue(2, out int moboLeds) && moboLeds == 120);
            Assert.Equal(new Rgb24(0xF4, 0xF7, 0x38), fakeClient.LastColorByDevice[2]);
        }
        finally
        {
            var dir = Path.GetDirectoryName(tempCfg);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }

    private sealed class FakeBootOpenRgbClient : IOpenRgbClient
    {
        private readonly List<OpenRgbDeviceInfo> _serverDevices =
        [
            new(0, "Kingston Fury RAM #1", "RAM", 12, DirectModeIndex: 0, ActiveModeIndex: 0, ActiveModeName: "Direct", ZoneCount: 1),
            new(1, "Kingston Fury RAM #2", "RAM", 12, DirectModeIndex: 0, ActiveModeIndex: 0, ActiveModeName: "Direct", ZoneCount: 1)
        ];

        public bool IsConnected { get; private set; }
        public uint NegotiatedProtocolVersion => 3;
        public int RefreshForceDirectCalls { get; private set; }
        public Dictionary<int, int> UpdatedLedCountsByDevice { get; } = new();
        public Dictionary<int, Rgb24> LastColorByDevice { get; } = new();

        public void AddLateMotherboardController()
        {
            _serverDevices.Add(new OpenRgbDeviceInfo(
                2, "ASUS TUF GAMING X670E-PLUS", "Motherboard", 120,
                DirectModeIndex: 1, ActiveModeIndex: 0, ActiveModeName: "Rainbow", ZoneCount: 3));
        }

        public Task<IReadOnlyList<OpenRgbDeviceInfo>> ConnectAsync(string host, int port, CancellationToken ct = default)
        {
            IsConnected = true;
            return Task.FromResult<IReadOnlyList<OpenRgbDeviceInfo>>(_serverDevices.ToList());
        }

        public Task<int> RequestControllerCountAsync(CancellationToken ct = default)
            => Task.FromResult(IsConnected ? _serverDevices.Count : -1);

        public Task<IReadOnlyList<OpenRgbDeviceInfo>> RefreshControllersAsync(bool forceDirectOnAll = true, CancellationToken ct = default)
        {
            if (forceDirectOnAll) RefreshForceDirectCalls++;
            var list = _serverDevices.Select(d => forceDirectOnAll
                ? d with { ActiveModeIndex = d.DirectModeIndex >= 0 ? d.DirectModeIndex : 0, ActiveModeName = "Direct" }
                : d).ToList();
            return Task.FromResult<IReadOnlyList<OpenRgbDeviceInfo>>(list);
        }

        public Task<OpenRgbDeviceInfo> EnsureDirectModeAsync(OpenRgbDeviceInfo device, bool forceSend = false, CancellationToken ct = default)
            => Task.FromResult(device with { ActiveModeIndex = device.DirectModeIndex >= 0 ? device.DirectModeIndex : 0, ActiveModeName = "Direct" });

        public Task<bool> ResizeZoneAsync(int deviceIndex, int zoneIndex, int newSize, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task<bool> UpdateDeviceLedsAsync(int deviceIndex, ReadOnlyMemory<Rgb24> colors, CancellationToken ct = default)
        {
            UpdatedLedCountsByDevice[deviceIndex] = colors.Length;
            if (colors.Length > 0)
                LastColorByDevice[deviceIndex] = colors.Span[0];
            return Task.FromResult(true);
        }

        public void Disconnect() => IsConnected = false;
        public void Dispose() => Disconnect();
    }
}
