using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class RendererTests
{
    [Fact]
    public void ColorExtractor_FindsVibrantDominantColor()
    {
        using var bmp = new SKBitmap(64, 64);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(0x10, 0x10, 0x10)); // Dark border
            using var paint = new SKPaint { Color = new SKColor(0xE1, 0x1D, 0x48) }; // Vivid crimson/pink
            canvas.DrawRect(10, 10, 44, 44, paint);
        }

        var dominant = ColorExtractor.ExtractDominantColor(bmp, SKColors.Cyan);
        Assert.True(dominant.Red > 180, $"Expected dominant red channel > 180, got {dominant}");
        Assert.True(dominant.Red > dominant.Green + 80);
    }

    [Theory]
    [InlineData(DisplayMode.GamingResources, LcdThemeStyle.CleanModern, 320, 240)]
    [InlineData(DisplayMode.GamingResources, LcdThemeStyle.CyberpunkSynthwave, 320, 240)]
    [InlineData(DisplayMode.GamingResources, LcdThemeStyle.CyberpunkSynthwave, 240, 320)]
    [InlineData(DisplayMode.MusicNowPlaying, LcdThemeStyle.CleanModern, 320, 240)]
    [InlineData(DisplayMode.MusicNowPlaying, LcdThemeStyle.CyberpunkSynthwave, 240, 320)]
    [InlineData(DisplayMode.AmbientWeather, LcdThemeStyle.CleanModern, 320, 240)]
    [InlineData(DisplayMode.AmbientWeather, LcdThemeStyle.CyberpunkSynthwave, 320, 240)]
    public void LcdFrameRenderer_RendersAllModesStylesAndOrientationsCleanly(
        DisplayMode mode, LcdThemeStyle style, int w, int h)
    {
        var cfg = new AppConfig();
        cfg.Display.ThemeStyle = style;

        var hw = new HardwareSnapshot(64f, 48f, 71f, 92f, 18.4f, 32f, 57.5f, "Ryzen 7 7800X3D", "RTX 4080", true, DateTime.UtcNow);
        var fps = new FpsSnapshot(true, 165, "Cyberpunk2077", "ETW", DateTime.UtcNow);
        var media = new MediaSnapshot(true, true, "A Very Long Synthwave Track Title That Scrolls", "Kavinsky", "OutRun", null, "#EC4899", "k1");
        var weather = new WeatherSnapshot("Roma", 21.5, 2, "Parz. nuvoloso", true, true, DateTime.UtcNow);

        using var renderer = new LcdFrameRenderer(() => hw, () => fps, () => media, () => weather);
        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);

        renderer.RenderFrame(canvas, w, h, cfg, mode, TimeSpan.FromSeconds(1.5));

        int nonBlack = 0;
        for (int y = 0; y < h; y += 4)
        {
            for (int x = 0; x < w; x += 4)
            {
                var px = bitmap.GetPixel(x, y);
                if (px.Red > 5 || px.Green > 5 || px.Blue > 5)
                    nonBlack++;
            }
        }

        Assert.True(nonBlack > 100, $"Expected rendered content for {mode}/{style} ({w}x{h}), found {nonBlack} non-black samples.");
    }

    [Theory]
    [InlineData(LcdThemeStyle.CleanModern)]
    [InlineData(LcdThemeStyle.CyberpunkSynthwave)]
    public void LcdFrameRenderer_NewEdgeToEdgeHud_PopulatesAllFiveCardsOn320x240(LcdThemeStyle style)
    {
        var cfg = new AppConfig();
        cfg.Display.ThemeStyle = style;
        cfg.Display.AccentColorHex = "#F4F738";

        var hw = new HardwareSnapshot(61f, 52f, 68f, 84f, 19.2f, 32f, 60f, "Ryzen 7 7800X3D", "RTX 4080", true, DateTime.UtcNow);
        var fps = new FpsSnapshot(true, 144, "Cyberpunk2077", "ETW", DateTime.UtcNow);
        var weather = new WeatherSnapshot("Roma", 18.0, 2, "Parz. nuvoloso", true, true, DateTime.UtcNow);

        using var renderer = new LcdFrameRenderer(() => hw, () => fps, () => MediaSnapshot.Empty, () => weather);
        using var bitmap = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);

        renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.GamingResources, TimeSpan.FromSeconds(1));

        // Verify each of the 5 edge-to-edge cards (Row 1: y=4..126, Row 2: y=130..236, split at y=128) has bright pixels
        SKRectI[] cards =
        [
            new(4, 4, 158, 126),     // GPU
            new(162, 4, 316, 126),   // CPU
            new(4, 130, 86, 236),    // FPS
            new(90, 130, 224, 236),  // RAM
            new(228, 130, 316, 236)  // Clock / Weather / Date
        ];

        foreach (var card in cards)
        {
            int brightPixels = 0;
            for (int y = card.Top + 4; y < card.Bottom - 4; y += 2)
            {
                for (int x = card.Left + 4; x < card.Right - 4; x += 2)
                {
                    var px = bitmap.GetPixel(x, y);
                    if (px.Red > 120 || px.Green > 120 || px.Blue > 150)
                        brightPixels++;
                }
            }
            Assert.True(brightPixels >= 15, $"Expected visible HUD graphics inside card {card} for style {style}, found {brightPixels}.");
        }
    }

    [Fact]
    public void LcdFrameRenderer_Mode1_CleanModernAndCyberpunkRenderDistinctPixels()
    {
        var hw = new HardwareSnapshot(61f, 52f, 68f, 84f, 19.2f, 32f, 60f, "Ryzen 7 7800X3D", "RTX 4080", true, DateTime.UtcNow);
        var fps = new FpsSnapshot(true, 144, "Cyberpunk2077", "ETW", DateTime.UtcNow);
        var weather = new WeatherSnapshot("Roma", 18.0, 2, "Parz. nuvoloso", true, true, DateTime.UtcNow);

        static byte[] RenderHud(LcdThemeStyle style, HardwareSnapshot h, FpsSnapshot f, WeatherSnapshot w)
        {
            var cfg = new AppConfig();
            cfg.Display.ThemeStyle = style;
            using var r = new LcdFrameRenderer(() => h, () => f, () => MediaSnapshot.Empty, () => w);
            using var bmp = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using var canvas = new SKCanvas(bmp);
            r.RenderFrame(canvas, 320, 240, cfg, DisplayMode.GamingResources, TimeSpan.FromSeconds(1));
            return bmp.Bytes;
        }

        var cleanBytes = RenderHud(LcdThemeStyle.CleanModern, hw, fps, weather);
        var cyberBytes = RenderHud(LcdThemeStyle.CyberpunkSynthwave, hw, fps, weather);
        Assert.NotEqual(cleanBytes, cyberBytes);
    }

    [Theory]
    [InlineData(LcdThemeStyle.CleanModern)]
    [InlineData(LcdThemeStyle.CyberpunkSynthwave)]
    [InlineData(LcdThemeStyle.AncientRome)]
    [InlineData(LcdThemeStyle.Western)]
    [InlineData(LcdThemeStyle.ComicBook)]
    [InlineData(LcdThemeStyle.Pompompurin)]
    [InlineData(LcdThemeStyle.Retro8Bit)]
    public void LcdFrameRenderer_AmbientWeather_ReactsVisuallyToWeatherCodesAndDayNight(LcdThemeStyle style)
    {
        static (byte[] Bytes, bool Animated) RenderWeather(LcdThemeStyle st, int wmoCode, bool isDay)
        {
            var cfg = new AppConfig();
            cfg.Display.ThemeStyle = st;
            var w = new WeatherSnapshot("Roma", 16.0, wmoCode, "Test", isDay, true, DateTime.UtcNow, 70, 14);
            using var r = new LcdFrameRenderer(() => HardwareSnapshot.Empty, () => FpsSnapshot.Empty, () => MediaSnapshot.Empty, () => w);
            using var bmp = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using var canvas = new SKCanvas(bmp);
            bool anim = r.RenderFrame(canvas, 320, 240, cfg, DisplayMode.AmbientWeather, TimeSpan.FromSeconds(2.95));
            return (bmp.Bytes, anim);
        }

        var (clearDay, _) = RenderWeather(style, 0, true);
        var (clearNight, _) = RenderWeather(style, 0, false);
        var (cloudy, _) = RenderWeather(style, 3, true);
        var (rain, animRain) = RenderWeather(style, 63, true);
        var (storm, animStorm) = RenderWeather(style, 95, false);
        var (snow, animSnow) = RenderWeather(style, 73, true);
        var (fog, _) = RenderWeather(style, 45, true);

        Assert.NotEqual(clearDay, clearNight);
        Assert.NotEqual(clearDay, cloudy);
        Assert.NotEqual(clearDay, rain);
        Assert.NotEqual(rain, snow);
        Assert.NotEqual(clearDay, fog);
        Assert.NotEqual(clearNight, storm);
        Assert.True(animRain);
        Assert.True(animStorm);
        Assert.True(animSnow);
    }

    [Fact]
    public void LcdFrameRenderer_UpdatesCachedCoverArt_WhenThumbnailArrivesLaterForSameTrack()
    {
        byte[]? thumb = null;
        var media = new MediaSnapshot(true, true, "Blinding Lights", "The Weeknd", "After Hours", thumb, string.Empty, "The Weeknd|Blinding Lights|After Hours", "Spotify");

        using var renderer = new LcdFrameRenderer(
            () => HardwareSnapshot.Empty,
            () => FpsSnapshot.Empty,
            () => media,
            () => WeatherSnapshot.Empty("Roma"));

        var cfg = new AppConfig();
        cfg.Display.ThemeStyle = LcdThemeStyle.CleanModern;

        using var bitmap = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);

        renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.MusicNowPlaying, TimeSpan.FromSeconds(1));
        var beforeArtPixel = bitmap.GetPixel(68, 82);

        // Now Spotify delivers the cover PNG asynchronously for the SAME track key
        using (var coverBmp = new SKBitmap(64, 64))
        {
            using (var c = new SKCanvas(coverBmp))
                c.Clear(new SKColor(0xFF, 0x00, 0xCC));
            using var img = SKImage.FromBitmap(coverBmp);
            using var data = img.Encode(SKEncodedImageFormat.Png, 100);
            thumb = data.ToArray();
        }

        media = media with { ThumbnailBytes = thumb };
        renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.MusicNowPlaying, TimeSpan.FromSeconds(2));
        var afterArtPixel = bitmap.GetPixel(68, 82);

        Assert.NotEqual(beforeArtPixel, afterArtPixel);
        Assert.True(afterArtPixel.Red > 200 && afterArtPixel.Green < 30, $"Expected magenta album art pixel, got {afterArtPixel}");
    }

    [Fact]
    public void LcdFrameRenderer_CyberpunkSynthwave_PreservesCustomAmbientBackgroundWithoutCoveringWithSun()
    {
        string tempPng = Path.Combine(Path.GetTempPath(), $"woof_outrun_bg_{Guid.NewGuid():N}.png");
        try
        {
            using (var bg = new SKBitmap(320, 240))
            {
                using (var c = new SKCanvas(bg))
                    c.Clear(new SKColor(0x00, 0xFF, 0x40));
                using var img = SKImage.FromBitmap(bg);
                using var data = img.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(tempPng, data.ToArray());
            }

            var cfg = new AppConfig();
            cfg.Display.ThemeStyle = LcdThemeStyle.CyberpunkSynthwave;
            cfg.Display.AmbientBackgroundPath = tempPng;
            cfg.Display.BackgroundOverlayOpacity = 0;

            var weather = new WeatherSnapshot("Roma", 20, 0, "Sereno", true, true, DateTime.UtcNow, 50, 5);
            using var renderer = new LcdFrameRenderer(() => HardwareSnapshot.Empty, () => FpsSnapshot.Empty, () => MediaSnapshot.Empty, () => weather);
            using var bmp = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using var canvas = new SKCanvas(bmp);

            renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.AmbientWeather, TimeSpan.FromSeconds(1));

            var skySample = bmp.GetPixel(20, 20);
            Assert.True(skySample.Green > 200 && skySample.Red < 40, $"Expected green custom background to stay visible, got {skySample}");
        }
        finally
        {
            try { File.Delete(tempPng); } catch { /* ignore */ }
        }
    }

    [Theory]
    [InlineData("wallpaper.png", true, BackgroundMediaKind.StaticImage)]
    [InlineData("PHOTO.JPG", true, BackgroundMediaKind.StaticImage)]
    [InlineData("bg.jpeg", true, BackgroundMediaKind.StaticImage)]
    [InlineData("art.bmp", true, BackgroundMediaKind.StaticImage)]
    [InlineData("pic.webp", true, BackgroundMediaKind.StaticImage)]
    [InlineData("loop.gif", true, BackgroundMediaKind.AnimatedGif)]
    [InlineData("clip.mp4", true, BackgroundMediaKind.MiniVideo)]
    [InlineData("loop.webm", true, BackgroundMediaKind.MiniVideo)]
    [InlineData("intro.MOV", true, BackgroundMediaKind.MiniVideo)]
    [InlineData("notes.txt", false, BackgroundMediaKind.Unsupported)]
    [InlineData("setup.exe", false, BackgroundMediaKind.Unsupported)]
    [InlineData("", false, BackgroundMediaKind.Unsupported)]
    public void BackgroundMediaHelper_ValidatesSupportedAndUnsupportedFormats(
        string path, bool expectedSupported, BackgroundMediaKind expectedKind)
    {
        var result = BackgroundMediaHelper.ValidateFile(path);
        Assert.Equal(expectedSupported, result.IsSupported);
        Assert.Equal(expectedKind, result.Kind);
    }

    [Theory]
    [InlineData(LcdThemeStyle.CleanModern)]
    [InlineData(LcdThemeStyle.CyberpunkSynthwave)]
    public void LcdFrameRenderer_RamCard_ShowRamInGbTrueVsFalse_RendersDistinctPixels(LcdThemeStyle style)
    {
        var hw = new HardwareSnapshot(58f, 45f, 64f, 79f, 19.8f, 32f, 62f, "Ryzen 7 7800X3D", "RTX 4080", true, DateTime.UtcNow);
        var fps = new FpsSnapshot(true, 144, "Game", "ETW", DateTime.UtcNow);
        var weather = new WeatherSnapshot("Roma", 19.0, 0, "Sereno", true, true, DateTime.UtcNow);

        static byte[] RenderRamCardRegion(LcdThemeStyle st, bool showRamInGb, HardwareSnapshot h, FpsSnapshot f, WeatherSnapshot w)
        {
            var cfg = new AppConfig();
            cfg.Display.ThemeStyle = st;
            cfg.Display.ShowRamInGb = showRamInGb;

            using var renderer = new LcdFrameRenderer(() => h, () => f, () => MediaSnapshot.Empty, () => w);
            using var bmp = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using var canvas = new SKCanvas(bmp);
            renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.GamingResources, TimeSpan.FromSeconds(1));

            var pixels = new List<byte>();
            for (int y = 132; y < 234; y += 2)
            {
                for (int x = 92; x < 222; x += 2)
                {
                    var px = bmp.GetPixel(x, y);
                    pixels.Add(px.Red);
                    pixels.Add(px.Green);
                    pixels.Add(px.Blue);
                }
            }
            return pixels.ToArray();
        }

        byte[] gbPixels = RenderRamCardRegion(style, true, hw, fps, weather);
        byte[] pctPixels = RenderRamCardRegion(style, false, hw, fps, weather);

        Assert.NotEqual(gbPixels, pctPixels);
    }

    [Theory]
    [InlineData(LcdThemeStyle.CleanModern)]
    [InlineData(LcdThemeStyle.CyberpunkSynthwave)]
    public void AmbientWeather_ShowsDynamicCityNameInWeatherCard_AndHandlesLongCityNames(LcdThemeStyle theme)
    {
        static byte[] RenderBottomWeatherBand(LcdThemeStyle t, string city)
        {
            var cfg = new AppConfig();
            cfg.Display.ThemeStyle = t;
            cfg.Display.Rotation = 0;

            var weather = new WeatherSnapshot(city, 15.0, 0, "Sereno", true, true, DateTime.UtcNow, 58, 11.5);

            using var renderer = new LcdFrameRenderer(() => HardwareSnapshot.Empty, () => FpsSnapshot.Empty, () => MediaSnapshot.Empty, () => weather);
            using var bmp = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using var canvas = new SKCanvas(bmp);
            renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.AmbientWeather, TimeSpan.FromSeconds(1));

            var pixels = new List<byte>();
            for (int y = 136; y < 236; y += 2)
            {
                for (int x = 12; x < 308; x += 2)
                {
                    var px = bmp.GetPixel(x, y);
                    pixels.Add(px.Red);
                    pixels.Add(px.Green);
                    pixels.Add(px.Blue);
                }
            }
            return pixels.ToArray();
        }

        byte[] romaPixels = RenderBottomWeatherBand(theme, "Roma");
        byte[] milanoPixels = RenderBottomWeatherBand(theme, "Milano");
        byte[] longCityPixels = RenderBottomWeatherBand(theme, "San Benedetto del Tronto Super Long City Name");

        Assert.NotEqual(romaPixels, milanoPixels);
        Assert.NotEqual(romaPixels, longCityPixels);
    }
}
