using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;
using WoofDisplayManager.Core.Rendering.Themes;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class WoofVisualThemeEngineTests
{
    private static readonly LcdThemeStyle[] RedesignedThemes =
    [
        LcdThemeStyle.AncientRome,
        LcdThemeStyle.Western,
        LcdThemeStyle.ComicBook,
        LcdThemeStyle.Pompompurin,
        LcdThemeStyle.Retro8Bit
    ];

    [Fact]
    public void WoofThemeRegistry_ExposesExactSevenThemes_WithUniqueStructuralPainters()
    {
        string[] expectedNames =
        [
            "Clean",
            "Cyberpunk",
            "S.P.Q.R.",
            "Western",
            "Comics",
            "Pompompurin",
            "8-Bit"
        ];

        Assert.Equal(7, WoofThemeRegistry.All.Count);
        Assert.Equal(expectedNames, WoofThemeRegistry.All.Select(t => t.DisplayNameEn).ToArray());
        Assert.Equal(expectedNames, WoofThemeRegistry.All.Select(t => t.DisplayNameIt).ToArray());

        // Every theme must have its own distinct structural gauge, spectrum, and weather style
        Assert.Equal(7, WoofThemeRegistry.All.Select(t => t.GaugeStyle).Distinct().Count());
        Assert.Equal(7, WoofThemeRegistry.All.Select(t => t.SpectrumStyle).Distinct().Count());
        Assert.Equal(7, WoofThemeRegistry.All.Select(t => t.WeatherStyle).Distinct().Count());

        // Removed themes must never appear
        string[] forbidden = ["Matrix", "Lovecraft", "Zelda", "Cybersecurity", "Noir", "Heroic"];
        foreach (string banned in forbidden)
        {
            Assert.DoesNotContain(WoofThemeRegistry.All, t =>
                t.DisplayNameEn.Contains(banned, StringComparison.OrdinalIgnoreCase)
                || t.DisplayNameIt.Contains(banned, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Theory]
    [InlineData(DisplayMode.GamingResources)]
    [InlineData(DisplayMode.MusicNowPlaying)]
    [InlineData(DisplayMode.AmbientWeather)]
    public void AllSevenThemes_AreStructurallyDistinctPairwise_EvenInGrayscale(DisplayMode mode)
    {
        var hw = new HardwareSnapshot(64f, 58f, 71f, 76f, 19.2f, 32f, 60f, "Ryzen 7 7800X3D", "RX 7800 XT", true, DateTime.UtcNow);
        var fps = new FpsSnapshot(true, 144, "Game", "ETW", DateTime.UtcNow);
        var media = new MediaSnapshot(
            true, true, "Midnight City", "M83", "Hurry Up", null, "#FF2A85", "k1",
            SourceAppName: "Spotify",
            StartTime: TimeSpan.Zero,
            EndTime: TimeSpan.FromSeconds(243),
            Position: TimeSpan.FromSeconds(82),
            TimelineUpdatedUtc: DateTimeOffset.UtcNow);
        var weather = new WeatherSnapshot("Roma", 17.0, 2, "Parz. nuvoloso", true, true, DateTime.UtcNow, 56, 10);

        var allStyles = Enum.GetValues<LcdThemeStyle>();
        var lumaByStyle = new Dictionary<LcdThemeStyle, byte[]>();

        foreach (var style in allStyles)
        {
            var cfg = new AppConfig();
            cfg.Display.ThemeStyle = style;
            cfg.Display.Rotation = 0;

            using var renderer = new LcdFrameRenderer(
                () => hw, () => fps, () => media, () => weather,
                spectrumProvider: (dest, _, _) =>
                {
                    for (int i = 0; i < dest.Length; i++)
                        dest[i] = 0.35f + 0.5f * MathF.Sin(i * 0.7f + 0.4f) * MathF.Sin(i * 0.7f + 0.4f);
                });

            using var bmp = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using var canvas = new SKCanvas(bmp);
            renderer.RenderFrame(canvas, 320, 240, cfg, mode, TimeSpan.FromSeconds(1.5));

            var luma = new byte[320 * 240];
            for (int y = 0; y < 240; y++)
            {
                for (int x = 0; x < 320; x++)
                {
                    var px = bmp.GetPixel(x, y);
                    luma[y * 320 + x] = (byte)(0.299f * px.Red + 0.587f * px.Green + 0.114f * px.Blue);
                }
            }
            lumaByStyle[style] = luma;
        }

        // Every pair of themes must differ noticeably even when stripped of color (grayscale)
        for (int i = 0; i < allStyles.Length; i++)
        {
            for (int j = i + 1; j < allStyles.Length; j++)
            {
                var a = allStyles[i];
                var b = allStyles[j];
                var la = lumaByStyle[a];
                var lb = lumaByStyle[b];

                int diffPixels = 0;
                for (int k = 0; k < la.Length; k++)
                {
                    if (Math.Abs(la[k] - lb[k]) > 14)
                        diffPixels++;
                }

                double ratio = (double)diffPixels / la.Length;
                bool bothLocked = (a == LcdThemeStyle.CleanModern && b == LcdThemeStyle.CyberpunkSynthwave)
                    || (b == LcdThemeStyle.CleanModern && a == LcdThemeStyle.CyberpunkSynthwave);
                double minRatio = bothLocked ? 0.10 : 0.18;
                Assert.True(ratio > minRatio,
                    $"Themes {a} vs {b} on {mode} had only {ratio:P1} grayscale pixel difference (expected >{minRatio:P0} structural distinction).");
            }
        }
    }

    [Theory]
    [InlineData(0, true, WeatherIconKind.ClearDay)]
    [InlineData(1, true, WeatherIconKind.ClearDay)]
    [InlineData(2, true, WeatherIconKind.PartlyCloudyDay)]
    [InlineData(3, true, WeatherIconKind.Cloudy)]
    [InlineData(45, true, WeatherIconKind.Fog)]
    [InlineData(48, false, WeatherIconKind.Fog)]
    [InlineData(61, true, WeatherIconKind.Rain)]
    [InlineData(80, false, WeatherIconKind.Rain)]
    [InlineData(73, true, WeatherIconKind.Snow)]
    [InlineData(85, false, WeatherIconKind.Snow)]
    [InlineData(95, true, WeatherIconKind.Thunderstorm)]
    [InlineData(99, false, WeatherIconKind.Thunderstorm)]
    [InlineData(0, false, WeatherIconKind.ClearNight)]
    [InlineData(1, false, WeatherIconKind.ClearNight)]
    [InlineData(2, false, WeatherIconKind.CloudyNight)]
    [InlineData(3, false, WeatherIconKind.CloudyNight)]
    public void WeatherIconClassifier_MapsWmoCodesAndDayNightToAllNineStates(int wmoCode, bool isDay, WeatherIconKind expected)
    {
        Assert.Equal(expected, WoofThemeIconPainter.ClassifyWeatherIcon(wmoCode, isDay));
    }

    [Fact]
    public void CustomWeatherIcons_AllFiveRedesignedThemes_HaveUniqueArtForAllNineWeatherStates()
    {
        using var painter = new WoofThemeIconPainter();
        var allStates = Enum.GetValues<WeatherIconKind>();
        Assert.Equal(9, allStates.Length);

        var renderedLuma = new Dictionary<(LcdThemeStyle, WeatherIconKind), byte[]>();

        foreach (var style in RedesignedThemes)
        {
            Assert.True(WoofThemeIconPainter.HasCustomIconSet(style));
            var tokens = WoofThemeRegistry.Resolve(style, "#F4F738");

            foreach (var kind in allStates)
            {
                using var bmp = new SKBitmap(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul));
                using var canvas = new SKCanvas(bmp);
                canvas.Clear(SKColors.Black);

                painter.DrawWeatherIcon(canvas, 32f, 32f, 44f, kind, tokens, TimeSpan.FromSeconds(0.7), animate: true);

                var luma = new byte[64 * 64];
                int lit = 0;
                for (int y = 0; y < 64; y++)
                {
                    for (int x = 0; x < 64; x++)
                    {
                        var px = bmp.GetPixel(x, y);
                        byte lv = (byte)(0.299f * px.Red + 0.587f * px.Green + 0.114f * px.Blue);
                        luma[y * 64 + x] = lv;
                        if (lv > 20) lit++;
                    }
                }

                Assert.True(lit > 80, $"Icon {style}/{kind} drew too few visible pixels ({lit}).");
                renderedLuma[(style, kind)] = luma;
            }

            // Within each theme, every weather state must be visually distinct from every other state
            for (int i = 0; i < allStates.Length; i++)
            {
                for (int j = i + 1; j < allStates.Length; j++)
                {
                    var a = renderedLuma[(style, allStates[i])];
                    var b = renderedLuma[(style, allStates[j])];
                    int diff = 0;
                    for (int k = 0; k < a.Length; k++)
                        if (Math.Abs(a[k] - b[k]) > 18) diff++;

                    Assert.True(diff > 40, $"Theme {style} weather icons {allStates[i]} and {allStates[j]} are too similar ({diff} diff pixels).");
                }
            }
        }

        // Across themes for the SAME weather state, each theme must produce genuinely different icon art (even in grayscale)
        foreach (var kind in allStates)
        {
            for (int i = 0; i < RedesignedThemes.Length; i++)
            {
                for (int j = i + 1; j < RedesignedThemes.Length; j++)
                {
                    var tA = RedesignedThemes[i];
                    var tB = RedesignedThemes[j];
                    var a = renderedLuma[(tA, kind)];
                    var b = renderedLuma[(tB, kind)];
                    int diff = 0;
                    for (int k = 0; k < a.Length; k++)
                        if (Math.Abs(a[k] - b[k]) > 18) diff++;

                    Assert.True(diff > 90, $"Weather icon {kind} looks too similar in grayscale between {tA} and {tB} ({diff} diff pixels).");
                }
            }
        }

        // Clean and Cyberpunk must NOT opt into the redesigned custom icon painter (preserved unchanged)
        Assert.False(WoofThemeIconPainter.HasCustomIconSet(LcdThemeStyle.CleanModern));
        Assert.False(WoofThemeIconPainter.HasCustomIconSet(LcdThemeStyle.CyberpunkSynthwave));
    }

    [Theory]
    [InlineData("Clean", LcdThemeStyle.CleanModern)]
    [InlineData("Cyberpunk", LcdThemeStyle.CyberpunkSynthwave)]
    [InlineData("S.P.Q.R.", LcdThemeStyle.AncientRome)]
    [InlineData("Western", LcdThemeStyle.Western)]
    [InlineData("Comics", LcdThemeStyle.ComicBook)]
    [InlineData("Comic Book", LcdThemeStyle.ComicBook)]
    [InlineData("Pompompurin", LcdThemeStyle.Pompompurin)]
    [InlineData("Pastel Paws", LcdThemeStyle.Pompompurin)]
    [InlineData("8-Bit", LcdThemeStyle.Retro8Bit)]
    [InlineData("8-Bit Retro", LcdThemeStyle.Retro8Bit)]
    [InlineData("Matrix", LcdThemeStyle.CleanModern)]
    [InlineData("Digital Rain", LcdThemeStyle.CleanModern)]
    [InlineData("Lovecraft", LcdThemeStyle.CleanModern)]
    [InlineData("Lovecraftian", LcdThemeStyle.CleanModern)]
    [InlineData("Eldritch", LcdThemeStyle.CleanModern)]
    [InlineData("Zelda", LcdThemeStyle.CleanModern)]
    [InlineData("Enchanted Realms", LcdThemeStyle.CleanModern)]
    [InlineData("Noir Vigilante", LcdThemeStyle.CleanModern)]
    [InlineData("DcStyle", LcdThemeStyle.CleanModern)]
    [InlineData("Heroic Pulse", LcdThemeStyle.CleanModern)]
    [InlineData("MarvelStyle", LcdThemeStyle.CleanModern)]
    [InlineData("Cybersecurity", LcdThemeStyle.CleanModern)]
    public void JsonMigration_AcceptsSevenFinalThemesAndFallsBackRemovedThemesToClean(string rawName, LcdThemeStyle expected)
    {
        Assert.Equal(expected, LcdThemeStyleJsonConverter.ParseOrMigrate(rawName));
    }

    [Fact]
    public void BatteryAlertPopupStyle_DifferentiatesRedesignedThemes_WhilePreservingCleanAndCyberpunk()
    {
        var clean = BatteryAlertPopupStyle.Resolve(LcdThemeStyle.CleanModern, "#F4F738");
        Assert.Equal(1.8, clean.BorderThickness);
        Assert.False(clean.UseHardShadow);
        Assert.False(clean.UsePixelCrispEdges);
        Assert.Equal(string.Empty, clean.HeaderPrefix);

        var cyber = BatteryAlertPopupStyle.Resolve(LcdThemeStyle.CyberpunkSynthwave, "#F4F738");
        Assert.Equal(1.8, cyber.BorderThickness);
        Assert.Equal(string.Empty, cyber.HeaderPrefix);

        var spqr = BatteryAlertPopupStyle.Resolve(LcdThemeStyle.AncientRome, "#F4F738");
        Assert.Equal("Georgia", spqr.PrimaryFontFamily);
        Assert.Equal("#D4AF37", spqr.BorderHex);

        var comic = BatteryAlertPopupStyle.Resolve(LcdThemeStyle.ComicBook, "#F4F738");
        Assert.Equal("Impact", comic.PrimaryFontFamily);
        Assert.True(comic.UseHardShadow);
        Assert.Equal("#0B0B10", comic.BorderHex);

        var purin = BatteryAlertPopupStyle.Resolve(LcdThemeStyle.Pompompurin, "#F4F738");
        Assert.Equal(18.0, purin.CornerRadius);

        var bit8 = BatteryAlertPopupStyle.Resolve(LcdThemeStyle.Retro8Bit, "#F4F738");
        Assert.True(bit8.UsePixelCrispEdges);
        Assert.Equal(0.0, bit8.CornerRadius);
        Assert.True(bit8.UseMonospace);
    }

    [Fact]
    public void AppColorMode_DefaultsToWoofOriginal_AndFollowLcdThemeAdaptsAllSevenThemes()
    {
        var cfg = new AppConfig();
        Assert.Equal(AppColorMode.WoofOriginal, cfg.General.ColorMode);

        // WOOF Original ignores the active LCD theme and keeps classic #120E1B / #F4F738
        var origEvenWithPurin = ThemePaletteResolver.GetPaletteForAppColorMode(AppColorMode.WoofOriginal, LcdThemeStyle.Pompompurin);
        Assert.Equal("#120E1B", origEvenWithPurin.SurfaceHex);
        Assert.Equal("#F4F738", origEvenWithPurin.AccentHex);
        Assert.False(origEvenWithPurin.IsLight);

        // Follow LCD Theme produces distinct palettes matching each LCD theme
        var followPurin = ThemePaletteResolver.GetPaletteForAppColorMode(AppColorMode.FollowLcdTheme, LcdThemeStyle.Pompompurin);
        Assert.True(followPurin.IsLight);
        Assert.Equal("#FFF6DC", followPurin.SurfaceHex);

        var followSpqr = ThemePaletteResolver.GetPaletteForAppColorMode(AppColorMode.FollowLcdTheme, LcdThemeStyle.AncientRome);
        Assert.Equal("#E6BD5A", followSpqr.AccentHex);

        var followWestern = ThemePaletteResolver.GetPaletteForAppColorMode(AppColorMode.FollowLcdTheme, LcdThemeStyle.Western);
        Assert.Equal("#E8A84C", followWestern.AccentHex);

        var followComics = ThemePaletteResolver.GetPaletteForAppColorMode(AppColorMode.FollowLcdTheme, LcdThemeStyle.ComicBook);
        Assert.Equal("#FFE500", followComics.AccentHex);

        var follow8Bit = ThemePaletteResolver.GetPaletteForAppColorMode(AppColorMode.FollowLcdTheme, LcdThemeStyle.Retro8Bit);
        Assert.Equal("#5DFC62", follow8Bit.AccentHex);

        // Clean follow respects custom accent color
        var followClean = ThemePaletteResolver.GetPaletteForAppColorMode(AppColorMode.FollowLcdTheme, LcdThemeStyle.CleanModern, "#00E5FF");
        Assert.Equal("#00E5FF", followClean.AccentHex);

        // Persistence round-trip
        string json = System.Text.Json.JsonSerializer.Serialize(new AppConfig
        {
            General = new GeneralConfig { ColorMode = AppColorMode.FollowLcdTheme }
        });
        var restored = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(json);
        Assert.NotNull(restored);
        Assert.Equal(AppColorMode.FollowLcdTheme, restored!.General.ColorMode);
    }

    [Theory]
    [InlineData("{\"Display\":{\"ThemeStyle\":2}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":5}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":7}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":8}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":10}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":12}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Matrix\"}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Digital Rain\"}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Lovecraft\"}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Zelda\"}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Enchanted Realms\"}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Noir Vigilante\"}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Heroic Pulse\"}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Pastel Paws\"}}", LcdThemeStyle.Pompompurin)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"S.P.Q.R.\"}}", LcdThemeStyle.AncientRome)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"8-Bit\"}}", LcdThemeStyle.Retro8Bit)]
    public void ConfigDeserialization_MigratesRemovedAndRenamedThemesSafely(string json, LcdThemeStyle expected)
    {
        var cfg = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(json);
        Assert.NotNull(cfg);
        Assert.Equal(expected, cfg!.Display.ThemeStyle);
    }

    [Fact]
    public void WesternBulletHoles_And_SpqrRomanHelmet_RenderVisiblyAcrossAllModes()
    {
        using var painter = new WoofThemeIconPainter();

        // 1. Standalone Outlaws bullet hole renders dark core + splinter contrast on parchment
        using (var bmp = new SKBitmap(new SKImageInfo(48, 48, SKColorType.Bgra8888, SKAlphaType.Premul)))
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(0xF2, 0xE6, 0xCE)); // ivory parchment
            painter.DrawOutlawsBulletHole(canvas, 24f, 24f, 4.5f, seed: 3);

            int darkPixels = 0;
            for (int y = 0; y < 48; y++)
                for (int x = 0; x < 48; x++)
                    if (bmp.GetPixel(x, y).Red < 80) darkPixels++;

            Assert.True(darkPixels > 45, $"Expected visible bullet hole core & cracks, got {darkPixels} dark pixels.");
            // Center pixel must be the pitch-black bullet core
            Assert.True(bmp.GetPixel(24, 24).Red < 35);
        }

        // 2. Standalone Ancient Roman helmet renders gold dome + crimson crest pixels
        using (var bmp = new SKBitmap(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul)))
        using (var canvas = new SKCanvas(bmp))
        {
            var spqrTokens = WoofThemeRegistry.Resolve(LcdThemeStyle.AncientRome, "#F4F738");
            canvas.Clear(SKColors.Transparent);
            painter.DrawRomanHelmet(canvas, 32f, 32f, 48f, spqrTokens);

            int goldPixels = 0;
            int crimsonPixels = 0;
            for (int y = 0; y < 64; y++)
            {
                for (int x = 0; x < 64; x++)
                {
                    var px = bmp.GetPixel(x, y);
                    if (px.Alpha < 180) continue;
                    if (px.Red > 190 && px.Green > 140 && px.Blue < 130) goldPixels++;
                    if (px.Red > 165 && px.Green < 95 && px.Blue < 70) crimsonPixels++;
                }
            }

            Assert.True(goldPixels > 180, $"Expected sculpted gold Roman helmet dome, got {goldPixels} gold pixels.");
            Assert.True(crimsonPixels > 140, $"Expected plumed crimson Roman crest, got {crimsonPixels} crimson pixels.");
        }

        // 3. Full-frame rendering across Gaming Stats, Music, and Ambient Weather in landscape & portrait
        var hw = new HardwareSnapshot(64f, 58f, 71f, 76f, 19.2f, 32f, 60f, "Ryzen 7 7800X3D", "RX 7800 XT", true, DateTime.UtcNow);
        var fps = new FpsSnapshot(true, 144, "Game", "ETW", DateTime.UtcNow);
        var media = new MediaSnapshot(
            true, true, "The Good, The Bad & The Ugly", "Ennio Morricone", "Classic Western", null, "#FF2A85", "k1",
            SourceAppName: "Spotify",
            StartTime: TimeSpan.Zero,
            EndTime: TimeSpan.FromSeconds(162),
            Position: TimeSpan.FromSeconds(64),
            TimelineUpdatedUtc: DateTimeOffset.UtcNow);
        var weather = new WeatherSnapshot("Roma", 18.0, 1, "Sereno", true, true, DateTime.UtcNow, 52, 11);

        string? exportDir = Environment.GetEnvironmentVariable("WOOF_THEME_PREVIEW_OUT");
        DisplayMode[] modes = [DisplayMode.GamingResources, DisplayMode.MusicNowPlaying, DisplayMode.AmbientWeather];
        LcdThemeStyle[] targetStyles = [LcdThemeStyle.Western, LcdThemeStyle.AncientRome];

        using SKBitmap? sheet = !string.IsNullOrWhiteSpace(exportDir)
            ? new SKBitmap(new SKImageInfo(320 * 3 + 32, 240 * 2 + 24, SKColorType.Bgra8888, SKAlphaType.Opaque))
            : null;
        using SKCanvas? sheetCanvas = sheet is not null ? new SKCanvas(sheet) : null;
        sheetCanvas?.Clear(new SKColor(0x12, 0x0E, 0x1B));

        for (int sIdx = 0; sIdx < targetStyles.Length; sIdx++)
        {
            var style = targetStyles[sIdx];
            var cfg = new AppConfig();
            cfg.Display.ThemeStyle = style;
            cfg.Display.Rotation = 0;

            using var renderer = new LcdFrameRenderer(
                () => hw, () => fps, () => media, () => weather,
                spectrumProvider: (dest, _, _) =>
                {
                    for (int i = 0; i < dest.Length; i++)
                        dest[i] = 0.30f + 0.55f * MathF.Sin(i * 0.65f + 0.4f) * MathF.Sin(i * 0.65f + 0.4f);
                });

            for (int mIdx = 0; mIdx < modes.Length; mIdx++)
            {
                using var bmp = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
                using var canvas = new SKCanvas(bmp);
                renderer.RenderFrame(canvas, 320, 240, cfg, modes[mIdx], TimeSpan.FromSeconds(1.2));
                sheetCanvas?.DrawBitmap(bmp, 8 + mIdx * 328, 8 + sIdx * 248);

                // Also verify portrait 240x320 renders cleanly
                using var portBmp = new SKBitmap(new SKImageInfo(240, 320, SKColorType.Bgra8888, SKAlphaType.Opaque));
                using var portCanvas = new SKCanvas(portBmp);
                renderer.RenderFrame(portCanvas, 240, 320, cfg, modes[mIdx], TimeSpan.FromSeconds(1.2));
            }
        }

        // 4. Verify S.P.Q.R. Music mode always preserves Spotify / YouTube cover art when provided
        byte[] blueCoverPng;
        using (var coverBmp = new SKBitmap(new SKImageInfo(32, 32, SKColorType.Bgra8888, SKAlphaType.Opaque)))
        using (var coverCanvas = new SKCanvas(coverBmp))
        {
            coverCanvas.Clear(new SKColor(0x10, 0x55, 0xE8));
            using var img = SKImage.FromBitmap(coverBmp);
            using var data = img.Encode(SKEncodedImageFormat.Png, 100);
            blueCoverPng = data.ToArray();
        }

        var mediaWithArt = media with { ThumbnailBytes = blueCoverPng, TrackKey = "spotify-cover-1" };
        var spqrCfg = new AppConfig();
        spqrCfg.Display.ThemeStyle = LcdThemeStyle.AncientRome;
        spqrCfg.Display.Rotation = 0;
        using (var rendererWithArt = new LcdFrameRenderer(() => hw, () => fps, () => mediaWithArt, () => weather))
        using (var bmp = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque)))
        using (var canvas = new SKCanvas(bmp))
        {
            rendererWithArt.RenderFrame(canvas, 320, 240, spqrCfg, DisplayMode.MusicNowPlaying, TimeSpan.FromSeconds(1.2));
            // Center of artRect (x=68, y=84) must show the blue Spotify/YouTube cover art, not the fallback helmet
            var centerPx = bmp.GetPixel(68, 84);
            Assert.True(centerPx.Blue > 180 && centerPx.Red < 80,
                $"Expected Spotify/YouTube cover art in S.P.Q.R. Music frame, got RGB({centerPx.Red},{centerPx.Green},{centerPx.Blue}).");
        }

        if (sheet is not null && !string.IsNullOrWhiteSpace(exportDir))
        {
            Directory.CreateDirectory(exportDir);
            string outPath = Path.Combine(exportDir, "western_spqr_preview.png");
            using var img = SKImage.FromBitmap(sheet);
            using var data = img.Encode(SKEncodedImageFormat.Png, 100);
            using var fs = File.Create(outPath);
            data.SaveTo(fs);
        }
    }
}
