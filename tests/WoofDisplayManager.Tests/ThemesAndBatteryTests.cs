using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class ThemesAndBatteryTests
{
    public static IEnumerable<object[]> AllSevenThemes()
    {
        foreach (var style in Enum.GetValues<LcdThemeStyle>())
            yield return [style];
    }

    [Fact]
    public void LcdThemeRegistry_ExposesExactSevenRequestedThemes_WithoutRemovedThemes()
    {
        Assert.Equal(7, LcdThemeRegistry.All.Count);
        Assert.Equal(7, Enum.GetValues<LcdThemeStyle>().Length);
        Assert.DoesNotContain(LcdThemeRegistry.All, d =>
            d.DisplayNameIt.Contains("Cybersecurity", StringComparison.OrdinalIgnoreCase)
            || d.DisplayNameEn.Contains("Cybersecurity", StringComparison.OrdinalIgnoreCase)
            || d.DisplayNameEn.Contains("Matrix", StringComparison.OrdinalIgnoreCase)
            || d.DisplayNameEn.Contains("Lovecraft", StringComparison.OrdinalIgnoreCase)
            || d.DisplayNameEn.Contains("Zelda", StringComparison.OrdinalIgnoreCase)
            || d.DisplayNameEn.Contains("Noir", StringComparison.OrdinalIgnoreCase)
            || d.DisplayNameEn.Contains("Heroic", StringComparison.OrdinalIgnoreCase));

        foreach (var style in Enum.GetValues<LcdThemeStyle>())
        {
            var desc = LcdThemeRegistry.Get(style);
            Assert.Equal(style, desc.Style);
            Assert.False(string.IsNullOrWhiteSpace(desc.DisplayNameIt));
            Assert.False(string.IsNullOrWhiteSpace(desc.DisplayNameEn));
            Assert.False(string.IsNullOrWhiteSpace(desc.HeaderPrefix));
        }
    }

    [Theory]
    [MemberData(nameof(AllSevenThemes))]
    public void LcdFrameRenderer_AllSevenThemes_RenderGamingMusicAndAmbientCleanly(LcdThemeStyle style)
    {
        var cfg = new AppConfig();
        cfg.Display.ThemeStyle = style;

        var hw = new HardwareSnapshot(62f, 54f, 69f, 81f, 18.6f, 32f, 58f, "Ryzen 7 7800X3D", "RTX 4080", true, DateTime.UtcNow);
        var fps = new FpsSnapshot(true, 165, "Cyberpunk2077", "ETW", DateTime.UtcNow);
        var media = new MediaSnapshot(
            true, true, "Resonance", "HOME", "Odyssey", null, "#FF2A85", "k1",
            SourceAppName: "Spotify",
            StartTime: TimeSpan.Zero,
            EndTime: TimeSpan.FromSeconds(212),
            Position: TimeSpan.FromSeconds(64),
            TimelineUpdatedUtc: DateTimeOffset.UtcNow);
        var weather = new WeatherSnapshot("Roma", 19.5, 2, "Parz. nuvoloso", true, true, DateTime.UtcNow, 58, 12);

        using var renderer = new LcdFrameRenderer(() => hw, () => fps, () => media, () => weather);
        using var bmp = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bmp);

        foreach (var mode in new[] { DisplayMode.GamingResources, DisplayMode.MusicNowPlaying, DisplayMode.AmbientWeather })
        {
            renderer.RenderFrame(canvas, 320, 240, cfg, mode, TimeSpan.FromSeconds(2.1));

            int visiblePixels = 0;
            for (int y = 0; y < 240; y += 4)
            {
                for (int x = 0; x < 320; x += 4)
                {
                    var px = bmp.GetPixel(x, y);
                    if (px.Red > 8 || px.Green > 8 || px.Blue > 8)
                        visiblePixels++;
                }
            }

            Assert.True(visiblePixels > 120, $"Theme {style} / Mode {mode} produced too few visible pixels ({visiblePixels}).");
        }
    }

    [Fact]
    public void LcdFrameRenderer_DistinctThemes_ProduceVisuallyDistinctFrames()
    {
        var hw = new HardwareSnapshot(60f, 50f, 65f, 75f, 16f, 32f, 50f, "CPU", "GPU", true, DateTime.UtcNow);
        var fps = new FpsSnapshot(true, 144, "Game", "ETW", DateTime.UtcNow);
        var weather = new WeatherSnapshot("Roma", 20, 0, "Sereno", true, true, DateTime.UtcNow, 50, 10);

        var renderedHashes = new HashSet<string>();
        using var bmp = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bmp);

        foreach (var style in Enum.GetValues<LcdThemeStyle>())
        {
            var cfg = new AppConfig();
            cfg.Display.ThemeStyle = style;
            using var renderer = new LcdFrameRenderer(() => hw, () => fps, () => MediaSnapshot.Empty, () => weather);
            renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.GamingResources, TimeSpan.FromSeconds(1));
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bmp.Bytes));
            Assert.True(renderedHashes.Add(hash), $"Theme {style} rendered identical frame to another theme!");
        }
    }

    [Theory]
    [InlineData("CyberTerminal", LcdThemeStyle.CyberpunkSynthwave)]
    [InlineData("VaporNeon", LcdThemeStyle.CyberpunkSynthwave)]
    [InlineData("OutrunSunset", LcdThemeStyle.CyberpunkSynthwave)]
    [InlineData("GamingCyberpunk", LcdThemeStyle.CyberpunkSynthwave)]
    [InlineData("Cybersecurity", LcdThemeStyle.CleanModern)]
    [InlineData("cybersecurity", LcdThemeStyle.CleanModern)]
    [InlineData("Matrix", LcdThemeStyle.CleanModern)]
    [InlineData("Lovecraft", LcdThemeStyle.CleanModern)]
    [InlineData("Zelda", LcdThemeStyle.CleanModern)]
    [InlineData("Pompompurin", LcdThemeStyle.Pompompurin)]
    [InlineData("UnknownRemovedTheme", LcdThemeStyle.CleanModern)]
    public void LcdThemeStyleJsonConverter_MigratesLegacyRemovedThemesCleanly(string raw, LcdThemeStyle expected)
    {
        Assert.Equal(expected, LcdThemeStyleJsonConverter.ParseOrMigrate(raw));
    }

    [Theory]
    [InlineData("""{"Display":{"Style":"CleanModern","MusicAmbientStyle":"CyberTerminal"}}""", LcdThemeStyle.CyberpunkSynthwave)]
    [InlineData("""{"Display":{"Style":"CleanModern","MusicAmbientStyle":"VaporNeon"}}""", LcdThemeStyle.CyberpunkSynthwave)]
    [InlineData("""{"Display":{"Style":"CleanModern","MusicAmbientStyle":"OutrunSunset"}}""", LcdThemeStyle.CyberpunkSynthwave)]
    [InlineData("""{"Display":{"Style":"GamingCyberpunk"}}""", LcdThemeStyle.CyberpunkSynthwave)]
    [InlineData("""{"Display":{"Style":"CleanModern"}}""", LcdThemeStyle.CleanModern)]
    [InlineData("""{"Display":{"ThemeStyle":"Zelda"}}""", LcdThemeStyle.CleanModern)]
    [InlineData("""{"Display":{"ThemeStyle":"Matrix"}}""", LcdThemeStyle.CleanModern)]
    [InlineData("""{"Display":{"ThemeStyle":"Lovecraft"}}""", LcdThemeStyle.CleanModern)]
    [InlineData("""{"Display":{"ThemeStyle":"CyberTerminal"}}""", LcdThemeStyle.CyberpunkSynthwave)]
    public void ConfigService_MigratesLegacyPreV09ConfigsCleanly(string legacyJson, LcdThemeStyle expectedTheme)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"woof_mig_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "config.json");

        try
        {
            File.WriteAllText(cfgPath, legacyJson);
            var svc = new ConfigService(cfgPath);
            Assert.Equal(expectedTheme, svc.Current.Display.ThemeStyle);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void BatteryAlertTracker_EnforcesThresholdCooldownChargingAndRearm()
    {
        var tracker = new BatteryAlertTracker();
        var t0 = new DateTime(2026, 12, 19, 14, 0, 0, DateTimeKind.Utc);
        var cooldown = TimeSpan.FromMinutes(30);

        var lowPad = new WirelessDeviceBatteryInfo("xinput:pad:0", "Xbox Controller #1", WirelessDeviceKind.Controller, 15, false, "XInput");
        var okMouse = new WirelessDeviceBatteryInfo("pnp:mouse", "G Pro X Superlight", WirelessDeviceKind.Mouse, 75, false, "Bluetooth/PnP");
        var chargingHeadset = new WirelessDeviceBatteryInfo("pnp:hs", "Arctis Nova Pro", WirelessDeviceKind.Headset, 10, true, "Bluetooth/PnP");

        // 1. Triggers ONLY for lowPad (<=20% and not charging)
        var alerts1 = tracker.Evaluate([lowPad, okMouse, chargingHeadset], true, 20, cooldown, t0);
        Assert.Single(alerts1);
        Assert.Equal("xinput:pad:0", alerts1[0].DeviceId);

        // 2. Within 30-minute cooldown -> suppressed
        var alerts2 = tracker.Evaluate([lowPad], true, 20, cooldown, t0.AddMinutes(15));
        Assert.Empty(alerts2);

        // 3. After 30-minute cooldown -> triggers again
        var alerts3 = tracker.Evaluate([lowPad], true, 20, cooldown, t0.AddMinutes(31));
        Assert.Single(alerts3);

        // 4. Re-arms immediately if charged above threshold + 10% (35%), then drops back to 18% even 5 minutes later
        tracker.Evaluate([lowPad with { BatteryPercent = 35 }], true, 20, cooldown, t0.AddMinutes(33));
        var alerts4 = tracker.Evaluate([lowPad with { BatteryPercent = 18 }], true, 20, cooldown, t0.AddMinutes(36));
        Assert.Single(alerts4);

        // 5. Disabled -> never triggers
        tracker.Reset();
        var alertsDisabled = tracker.Evaluate([lowPad], false, 20, cooldown, t0.AddHours(2));
        Assert.Empty(alertsDisabled);
    }

    [Fact]
    public void WirelessBatteryService_InfersDeviceKindsAndResolvesPopupStylePerTheme()
    {
        Assert.Equal(WirelessDeviceKind.Controller, WirelessBatteryService.InferDeviceKind("Xbox Wireless Controller"));
        Assert.Equal(WirelessDeviceKind.Mouse, WirelessBatteryService.InferDeviceKind("Logitech G Pro X Superlight Mouse"));
        Assert.Equal(WirelessDeviceKind.Keyboard, WirelessBatteryService.InferDeviceKind("Keychron K2 Keyboard"));
        Assert.Equal(WirelessDeviceKind.Headset, WirelessBatteryService.InferDeviceKind("SteelSeries Arctis Nova Headset"));

        foreach (var style in Enum.GetValues<LcdThemeStyle>())
        {
            var popup = BatteryAlertPopupStyle.Resolve(style, "#F4F738", "#00F0FF");
            Assert.Equal(style, popup.ThemeStyle);
            Assert.StartsWith("#", popup.CardBackgroundHex);
            Assert.StartsWith("#", popup.PrimaryAccentHex);
            Assert.Equal("#00F0FF", popup.SecondaryAccentHex);
        }
    }

    [Fact]
    public void StartupTaskService_BuildsReliableSidDelayedTaskXmlAndExtractsCommand()
    {
        const string exePath = @"C:\Progetti\WoofDisplayHub\WoofDisplayManager.exe";
        string xml = StartupTaskService.BuildTaskXml(exePath, startMinimized: true, userId: "S-1-5-21-123456-1001", logonDelaySeconds: 4);

        Assert.Contains("<Delay>PT4S</Delay>", xml);
        Assert.Contains("<UserId>S-1-5-21-123456-1001</UserId>", xml);
        Assert.Contains("<RunLevel>HighestAvailable</RunLevel>", xml);
        Assert.Contains("<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>", xml);
        Assert.Contains("<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>", xml);
        Assert.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", xml);
        Assert.Contains("<MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>", xml);
        Assert.Contains("<Arguments>--minimized</Arguments>", xml);
        Assert.Contains(@"<WorkingDirectory>C:\Progetti\WoofDisplayHub</WorkingDirectory>", xml);

        string? extracted = StartupTaskService.TryExtractCommandFromTaskXml(xml);
        Assert.Equal(exePath, extracted);
    }
}
