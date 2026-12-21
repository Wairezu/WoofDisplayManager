using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;
using WoofDisplayManager.Core.Rendering.Themes;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class WoofVisualThemeEngineTests
{
    [Fact]
    public void WoofThemeRegistry_ExposesExactTenThemes_WithUniqueStructuralPainters()
    {
        string[] expectedNames =
        [
            "Clean",
            "Cyberpunk",
            "Matrix",
            "S.P.Q.R.",
            "Western",
            "Lovecraft",
            "Comics",
            "Pompompurin",
            "Zelda",
            "8-Bit"
        ];

        Assert.Equal(10, WoofThemeRegistry.All.Count);
        Assert.Equal(expectedNames, WoofThemeRegistry.All.Select(t => t.DisplayNameEn).ToArray());
        Assert.Equal(expectedNames, WoofThemeRegistry.All.Select(t => t.DisplayNameIt).ToArray());

        // Every theme must have its own distinct structural gauge and spectrum geometry
        Assert.Equal(10, WoofThemeRegistry.All.Select(t => t.GaugeStyle).Distinct().Count());
        Assert.Equal(10, WoofThemeRegistry.All.Select(t => t.SpectrumStyle).Distinct().Count());
        Assert.Equal(10, WoofThemeRegistry.All.Select(t => t.WeatherStyle).Distinct().Count());

        // Removed themes must never appear
        Assert.DoesNotContain(WoofThemeRegistry.All, t =>
            t.DisplayNameEn.Contains("Cybersecurity", StringComparison.OrdinalIgnoreCase)
            || t.DisplayNameEn.Contains("Noir", StringComparison.OrdinalIgnoreCase)
            || t.DisplayNameEn.Contains("Heroic", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(DisplayMode.GamingResources)]
    [InlineData(DisplayMode.MusicNowPlaying)]
    [InlineData(DisplayMode.AmbientWeather)]
    public void PilotThemes_CyberpunkVsSpqr_AreStructurallyDistinctEvenInGrayscale(DisplayMode mode)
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

        byte[] RenderGrayscaleEdgeMap(LcdThemeStyle style)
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
            return luma;
        }

        byte[] cyberLuma = RenderGrayscaleEdgeMap(LcdThemeStyle.CyberpunkSynthwave);
        byte[] spqrLuma = RenderGrayscaleEdgeMap(LcdThemeStyle.AncientRome);

        int structurallyDifferentPixels = 0;
        for (int i = 0; i < cyberLuma.Length; i++)
        {
            if (Math.Abs(cyberLuma[i] - spqrLuma[i]) > 14)
                structurallyDifferentPixels++;
        }

        double diffRatio = (double)structurallyDifferentPixels / cyberLuma.Length;
        Assert.True(diffRatio > 0.25,
            $"Cyberpunk vs S.P.Q.R. on {mode} grayscale diff ratio was only {diffRatio:P1} (expected >25% structural distinction).");
    }

    [Theory]
    [InlineData("Clean", LcdThemeStyle.CleanModern)]
    [InlineData("Cyberpunk", LcdThemeStyle.CyberpunkSynthwave)]
    [InlineData("Matrix", LcdThemeStyle.Matrix)]
    [InlineData("Digital Rain", LcdThemeStyle.Matrix)]
    [InlineData("S.P.Q.R.", LcdThemeStyle.AncientRome)]
    [InlineData("Western", LcdThemeStyle.Western)]
    [InlineData("Lovecraft", LcdThemeStyle.Lovecraftian)]
    [InlineData("Eldritch", LcdThemeStyle.Lovecraftian)]
    [InlineData("Comics", LcdThemeStyle.ComicBook)]
    [InlineData("Comic Book", LcdThemeStyle.ComicBook)]
    [InlineData("Pompompurin", LcdThemeStyle.Pompompurin)]
    [InlineData("Pastel Paws", LcdThemeStyle.Pompompurin)]
    [InlineData("Zelda", LcdThemeStyle.Zelda)]
    [InlineData("Enchanted Realms", LcdThemeStyle.Zelda)]
    [InlineData("8-Bit", LcdThemeStyle.Retro8Bit)]
    [InlineData("8-Bit Retro", LcdThemeStyle.Retro8Bit)]
    [InlineData("Noir Vigilante", LcdThemeStyle.CleanModern)]
    [InlineData("DcStyle", LcdThemeStyle.CleanModern)]
    [InlineData("Heroic Pulse", LcdThemeStyle.CleanModern)]
    [InlineData("MarvelStyle", LcdThemeStyle.CleanModern)]
    [InlineData("Cybersecurity", LcdThemeStyle.CleanModern)]
    public void JsonMigration_AcceptsV11NamesV10AliasesAndRemovedThemeFallbacks(string rawName, LcdThemeStyle expected)
    {
        Assert.Equal(expected, LcdThemeStyleJsonConverter.ParseOrMigrate(rawName));
    }

    [Fact]
    public void BatteryAlertPopupStyle_InheritsThemeTypographyAndColors()
    {
        var spqr = BatteryAlertPopupStyle.Resolve(LcdThemeStyle.AncientRome, "#F4F738");
        Assert.Equal("Georgia", spqr.PrimaryFontFamily);

        var rain = BatteryAlertPopupStyle.Resolve(LcdThemeStyle.Matrix, "#F4F738");
        Assert.Equal("Consolas", rain.PrimaryFontFamily);
        Assert.True(rain.UseMonospace);

        var comic = BatteryAlertPopupStyle.Resolve(LcdThemeStyle.ComicBook, "#F4F738");
        Assert.Equal("Impact", comic.PrimaryFontFamily);
    }

    [Theory]
    [InlineData("{\"Display\":{\"ThemeStyle\":7}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":8}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":12}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Noir Vigilante\"}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Heroic Pulse\"}}", LcdThemeStyle.CleanModern)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Digital Rain\"}}", LcdThemeStyle.Matrix)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Pastel Paws\"}}", LcdThemeStyle.Pompompurin)]
    [InlineData("{\"Display\":{\"ThemeStyle\":\"Enchanted Realms\"}}", LcdThemeStyle.Zelda)]
    public void ConfigDeserialization_MigratesRemovedAndRenamedThemesSafely(string json, LcdThemeStyle expected)
    {
        var cfg = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(json);
        Assert.NotNull(cfg);
        Assert.Equal(expected, cfg!.Display.ThemeStyle);
    }
}
