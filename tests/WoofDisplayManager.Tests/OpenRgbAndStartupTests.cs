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
        Assert.Equal(OpenRgbSdkClient.PacketUpdateMode, BinaryPrimitives.ReadUInt32LittleEndian(pkt.AsSpan(8, 4)));
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(pkt.AsSpan(20, 4)));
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
}
