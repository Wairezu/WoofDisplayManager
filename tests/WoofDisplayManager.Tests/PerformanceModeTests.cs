using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class PerformanceModeTests
{
    [Fact]
    public void PerformanceModeTracker_TransitionsBetweenDesktopAndGamingWithGracePeriod()
    {
        var tracker = new PerformanceModeTracker();
        var t0 = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);

        // Starts in Desktop mode
        Assert.Equal(RenderPerformanceMode.Desktop, tracker.CurrentMode);
        Assert.True(tracker.AllowDecorativeThemeAnimations);

        // Active game immediately enters Gaming mode
        var gameFps = new FpsSnapshot(true, 144, "Cyberpunk2077", "ETW", t0);
        Assert.Equal(RenderPerformanceMode.Gaming, tracker.Update(gameFps, exitGraceSeconds: 5, t0));
        Assert.False(tracker.AllowDecorativeThemeAnimations);

        // Brief Alt+Tab within grace window stays in Gaming mode (no flicker)
        var idleFps = new FpsSnapshot(false, 0, "", "None", t0.AddSeconds(3));
        Assert.Equal(RenderPerformanceMode.Gaming, tracker.Update(idleFps, exitGraceSeconds: 5, t0.AddSeconds(3)));

        // Once grace window expires, cleanly returns to Desktop mode
        Assert.Equal(RenderPerformanceMode.Desktop, tracker.Update(idleFps, exitGraceSeconds: 5, t0.AddSeconds(6)));
        Assert.True(tracker.AllowDecorativeThemeAnimations);
    }

    [Fact]
    public void GamingPerformanceMode_ThrottlesDecorativeThemeAnimations_WhileKeepingLiveTelemetryActive()
    {
        var cfg = new AppConfig();
        cfg.Display.ThemeStyle = LcdThemeStyle.Retro8Bit; // 8-Bit has decorative twinkling star animation
        cfg.AutoSwitch.GameIdleGraceSeconds = 0;

        var hw1 = new HardwareSnapshot(55f, 35f, 60f, 40f, 16f, 32f, 50f, "CPU", "GPU", true, DateTime.UtcNow);
        var hw2 = new HardwareSnapshot(78f, 92f, 81f, 99f, 24f, 32f, 75f, "CPU", "GPU", true, DateTime.UtcNow);
        var currentHw = hw1;
        var currentFps = FpsSnapshot.Empty;
        var weather = new WeatherSnapshot("Roma", 18, 0, "Sereno", true, true, DateTime.UtcNow, 50, 10);

        using var renderer = new LcdFrameRenderer(() => currentHw, () => currentFps, () => MediaSnapshot.Empty, () => weather);
        using var bmp = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bmp);

        // Desktop mode: Digital Rain backdrop requests decorative animation frames
        bool desktopAnimated = renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.GamingResources, TimeSpan.FromSeconds(1));
        Assert.Equal(RenderPerformanceMode.Desktop, renderer.CurrentPerformanceMode);
        Assert.True(desktopAnimated);

        // Gaming mode: decorative animation is throttled (returns false -> 1 FPS static cadence)
        currentFps = new FpsSnapshot(true, 165, "Warzone", "ETW", DateTime.UtcNow);
        bool gamingAnimated = renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.GamingResources, TimeSpan.FromSeconds(2));
        Assert.Equal(RenderPerformanceMode.Gaming, renderer.CurrentPerformanceMode);
        Assert.False(gamingAnimated);
        byte[] frameWithHw1 = bmp.Bytes.ToArray();

        // Live hardware telemetry updates STILL render accurately in Gaming mode!
        currentHw = hw2;
        currentFps = new FpsSnapshot(true, 210, "Warzone", "ETW", DateTime.UtcNow);
        renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.GamingResources, TimeSpan.FromSeconds(3));
        byte[] frameWithHw2 = bmp.Bytes.ToArray();

        Assert.NotEqual(frameWithHw1, frameWithHw2);
    }
}
