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
}
