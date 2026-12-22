using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class SettingsAndDiagnosticsTests
{
    [Fact]
    public void DiagnosticLogExporter_SanitizePath_RemovesWindowsAndUnixUsernames()
    {
        Assert.Equal(@"C:\Users\<USER>\AppData\Roaming\WoofDisplayHub\config.json",
            DiagnosticLogExporter.SanitizePath(@"C:\Users\MarcoRossi\AppData\Roaming\WoofDisplayHub\config.json"));
        Assert.Equal("/home/<USER>/projects/test.gif",
            DiagnosticLogExporter.SanitizePath("/home/alice/projects/test.gif"));
        Assert.Equal("(none)", DiagnosticLogExporter.SanitizePath("  "));
    }

    [Fact]
    public void DiagnosticLogExporter_BuildSanitizedReport_IncludesWirelessAndHardwareWithoutPersonalPaths()
    {
        var cfg = new AppConfig();
        cfg.Display.ThemeStyle = LcdThemeStyle.AncientRome;
        cfg.Display.GamingBackgroundPath = @"C:\Users\SecretUsername\Pictures\bg.gif";
        cfg.General.CloseBehavior = CloseBehavior.AskEveryTime;

        var hw = new HardwareSnapshot(61.5f, 42f, 67.2f, 80f, 18.4f, 32f, 57.5f, "Ryzen 7 7800X3D", "RX 7800 XT", true, DateTime.UtcNow);
        var devices = new List<WirelessDeviceState>
        {
            new(
                StableDeviceId: "ble:dev1",
                OriginalName: "Superlight 2",
                CustomAlias: "Mouse Gaming",
                Kind: WirelessDeviceKind.Mouse,
                ConnectionType: WirelessConnectionType.Ble,
                IsDetected: true,
                IsConnected: true,
                BatteryPercent: 72,
                ChargingState: WirelessChargingState.Discharging,
                SupportLevel: WirelessSupportLevel.Full,
                IsLowBattery: false,
                EffectiveLowThresholdPercent: 20,
                Source: "BLE GATT",
                Manufacturer: "Logitech",
                Model: "G Pro X",
                HardwareId: "VID_046D&PID_C547",
                ContainerId: null,
                EstimatedRemainingMinutes: null,
                DiagnosticNotes: null,
                LastUpdatedUtc: DateTime.UtcNow)
        };

        var input = new DiagnosticSnapshotInput(
            AppVersion: "1.1.0",
            Config: cfg,
            DisplayConnectionStatus: "Connected",
            HardwareProtocolSummary: "FBL: 0x32 • RGB565: LE",
            IsGamingPerformanceMode: true,
            Hardware: hw,
            OpenRgbStatus: "Connected (3 devices)",
            OpenRgbDeviceCount: 3,
            WirelessDevices: devices);

        string report = DiagnosticLogExporter.BuildSanitizedReport(input, new DateTime(2026, 12, 21, 19, 0, 0, DateTimeKind.Utc));

        Assert.Contains("App Version:     1.1.0", report);
        Assert.Contains("PerformanceMode:      Gaming (low-overhead)", report);
        Assert.Contains("ThemeStyle:      AncientRome", report);
        Assert.Contains("Support=Full", report);
        Assert.Contains("Battery=72%", report);
        Assert.Contains("HasAlias=True", report);
        Assert.DoesNotContain("SecretUsername", report);
        Assert.DoesNotContain(@"C:\Users\", report);
    }

    [Fact]
    public void ConfigService_ResetToDefaults_RestoresDefaultsPreservesLastSeenVersionAndLeavesExternalFilesUntouched()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"woof_reset_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "config.json");
        string externalAsset = Path.Combine(tempDir, "my_wallpaper.gif");
        File.WriteAllText(externalAsset, "fake-gif-bytes");

        try
        {
            var svc = new ConfigService(cfgPath);
            svc.Update(c =>
            {
                c.General.Language = "en";
                c.General.CloseBehavior = CloseBehavior.ExitApplication;
                c.General.StartWithWindows = true;
                c.General.LastSeenAppVersion = "1.1.0";
                c.Display.ThemeStyle = LcdThemeStyle.Retro8Bit;
                c.Display.GamingBackgroundPath = externalAsset;
                c.Battery.LowBatteryThresholdPercent = 35;
                c.Battery.DeviceAliases["xinput:pad:0"] = "Pad Custom";
            });

            svc.ResetToDefaults();

            Assert.Equal("it", svc.Current.General.Language);
            Assert.Equal(CloseBehavior.AskEveryTime, svc.Current.General.CloseBehavior);
            Assert.False(svc.Current.General.StartWithWindows);
            Assert.Equal("1.1.0", svc.Current.General.LastSeenAppVersion);
            Assert.Equal(LcdThemeStyle.CleanModern, svc.Current.Display.ThemeStyle);
            Assert.True(string.IsNullOrEmpty(svc.Current.Display.GamingBackgroundPath));
            Assert.Equal(20, svc.Current.Battery.LowBatteryThresholdPercent);
            Assert.Empty(svc.Current.Battery.DeviceAliases);

            // External user file on disk MUST remain completely untouched
            Assert.True(File.Exists(externalAsset));

            // Reload from disk verifies persistence
            var reloaded = new ConfigService(cfgPath);
            Assert.Equal(CloseBehavior.AskEveryTime, reloaded.Current.General.CloseBehavior);
            Assert.Equal("1.1.0", reloaded.Current.General.LastSeenAppVersion);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
