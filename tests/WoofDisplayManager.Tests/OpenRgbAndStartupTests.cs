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
}
