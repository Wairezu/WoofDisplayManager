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
    [InlineData(DisplayMode.GamingResources, VisualStyle.CleanModern, 320, 240)]
    [InlineData(DisplayMode.GamingResources, VisualStyle.GamingCyberpunk, 320, 240)]
    [InlineData(DisplayMode.GamingResources, VisualStyle.GamingCyberpunk, 240, 320)]
    [InlineData(DisplayMode.MusicNowPlaying, VisualStyle.CleanModern, 320, 240)]
    [InlineData(DisplayMode.MusicNowPlaying, VisualStyle.GamingCyberpunk, 240, 320)]
    [InlineData(DisplayMode.AmbientWeather, VisualStyle.CleanModern, 320, 240)]
    [InlineData(DisplayMode.AmbientWeather, VisualStyle.GamingCyberpunk, 320, 240)]
    public void LcdFrameRenderer_RendersAllModesStylesAndOrientationsCleanly(
        DisplayMode mode, VisualStyle style, int w, int h)
    {
        var cfg = new AppConfig();
        cfg.Display.Style = style;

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
    [InlineData(VisualStyle.CleanModern)]
    [InlineData(VisualStyle.GamingCyberpunk)]
    public void LcdFrameRenderer_NewEdgeToEdgeHud_PopulatesAllFiveCardsOn320x240(VisualStyle style)
    {
        var cfg = new AppConfig();
        cfg.Display.Style = style;
        cfg.Display.AccentColorHex = "#F4F738";

        var hw = new HardwareSnapshot(61f, 52f, 68f, 84f, 19.2f, 32f, 60f, "Ryzen 7 7800X3D", "RTX 4080", true, DateTime.UtcNow);
        var fps = new FpsSnapshot(true, 144, "Cyberpunk2077", "ETW", DateTime.UtcNow);
        var weather = new WeatherSnapshot("Roma", 18.0, 2, "Parz. nuvoloso", true, true, DateTime.UtcNow);

        using var renderer = new LcdFrameRenderer(() => hw, () => fps, () => MediaSnapshot.Empty, () => weather);
        using var bitmap = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);

        renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.GamingResources, TimeSpan.FromSeconds(1));

        // Verify outer 4px Lemon & Violet background frame (#120E1B)
        var cornerPx = bitmap.GetPixel(1, 1);
        Assert.Equal(0x12, cornerPx.Red);
        Assert.Equal(0x0E, cornerPx.Green);
        Assert.Equal(0x1B, cornerPx.Blue);

        // Verify each of the 5 edge-to-edge cards has bright foreground/gauge pixels distinct from card background (#1C152B)
        SKRectI[] cards =
        [
            new(4, 4, 158, 144),     // GPU
            new(162, 4, 316, 144),   // CPU
            new(4, 148, 86, 236),    // FPS
            new(90, 148, 224, 236),  // RAM
            new(228, 148, 316, 236)  // Clock / Weather / Date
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
    public void LcdFrameRenderer_MusicMode_UpdatesAlbumArtWhenDelayedThumbnailArrivesForSameTrack()
    {
        var cfg = new AppConfig();
        var currentMedia = new MediaSnapshot(
            true, true, "Nightcall", "Kavinsky", "OutRun",
            ThumbnailBytes: null, DominantColorHex: "#F4F738", TrackKey: "Kavinsky|Nightcall|OutRun", SourceAppName: "Spotify");

        using var renderer = new LcdFrameRenderer(
            () => HardwareSnapshot.Empty,
            () => FpsSnapshot.Empty,
            () => currentMedia,
            () => WeatherSnapshot.Empty("Roma"));

        using var bitmap = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);

        // First render: Spotify title arrived before thumbnail (ThumbnailBytes == null)
        renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.MusicNowPlaying, TimeSpan.FromSeconds(0.5));
        var beforeArtPixel = bitmap.GetPixel(40, 120); // inside cover art box (16..140, 58..182)

        // Second render: Spotify thumbnail arrives 500ms later for the EXACT same TrackKey (bright solid magenta cover)
        byte[] coverPng;
        using (var coverBmp = new SKBitmap(64, 64))
        {
            using (var c = new SKCanvas(coverBmp))
                c.Clear(new SKColor(0xFF, 0x00, 0x80));
            using var img = SKImage.FromBitmap(coverBmp);
            using var data = img.Encode(SKEncodedImageFormat.Png, 100);
            coverPng = data.ToArray();
        }

        currentMedia = currentMedia with { ThumbnailBytes = coverPng, DominantColorHex = "#FF0080" };
        renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.MusicNowPlaying, TimeSpan.FromSeconds(1.0));
        var afterArtPixel = bitmap.GetPixel(40, 120);

        Assert.NotEqual(beforeArtPixel, afterArtPixel);
        Assert.True(afterArtPixel.Red > 200 && afterArtPixel.Green < 30, $"Expected magenta album art pixel, got {afterArtPixel}");
    }
}
