using SkiaSharp;
using Xunit;
using WoofDisplayManager.Core.Display;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.Tests;

public sealed class ScreenCastTests
{
    [Fact]
    public void ComputeFitRects_Letterbox_Widescreen16By9_CentersVerticallyWithBars()
    {
        var result = ScreenCastGeometry.ComputeFitRects(2560, 1440, 320, 240, ScreenCastFitMode.Letterbox);

        Assert.Equal(new SKRect(0, 0, 2560, 1440), result.SourceRect);
        Assert.Equal(0f, result.DestRect.Left, precision: 2);
        Assert.Equal(320f, result.DestRect.Right, precision: 2);
        // 320 / (16/9) = 180px height -> top=30, bottom=210
        Assert.Equal(30f, result.DestRect.Top, precision: 2);
        Assert.Equal(210f, result.DestRect.Bottom, precision: 2);
    }

    [Fact]
    public void ComputeFitRects_Letterbox_PortraitSource_CentersHorizontallyWithBars()
    {
        var result = ScreenCastGeometry.ComputeFitRects(1080, 1920, 320, 240, ScreenCastFitMode.Letterbox);

        Assert.Equal(new SKRect(0, 0, 1080, 1920), result.SourceRect);
        // 240 * (9/16) = 135px width -> left=92.5, right=227.5
        Assert.Equal(92.5f, result.DestRect.Left, precision: 2);
        Assert.Equal(227.5f, result.DestRect.Right, precision: 2);
        Assert.Equal(0f, result.DestRect.Top, precision: 2);
        Assert.Equal(240f, result.DestRect.Bottom, precision: 2);
    }

    [Fact]
    public void ComputeFitRects_Crop_Widescreen16By9_Fills320x240WithoutDistortion()
    {
        var result = ScreenCastGeometry.ComputeFitRects(2560, 1440, 320, 240, ScreenCastFitMode.Crop);

        Assert.Equal(new SKRect(0, 0, 320, 240), result.DestRect);
        // 1440 * (4/3) = 1920 width cropped centered out of 2560 -> left=320, right=2240
        Assert.Equal(320f, result.SourceRect.Left, precision: 2);
        Assert.Equal(2240f, result.SourceRect.Right, precision: 2);
        Assert.Equal(0f, result.SourceRect.Top, precision: 2);
        Assert.Equal(1440f, result.SourceRect.Bottom, precision: 2);
    }

    [Fact]
    public void ComputeFitRects_Crop_PortraitSource_CropsTopAndBottomEvenly()
    {
        var result = ScreenCastGeometry.ComputeFitRects(1080, 1920, 320, 240, ScreenCastFitMode.Crop);

        Assert.Equal(new SKRect(0, 0, 320, 240), result.DestRect);
        // 1080 / (4/3) = 810 height cropped centered out of 1920 -> top=555, bottom=1365
        Assert.Equal(0f, result.SourceRect.Left, precision: 2);
        Assert.Equal(1080f, result.SourceRect.Right, precision: 2);
        Assert.Equal(555f, result.SourceRect.Top, precision: 2);
        Assert.Equal(1365f, result.SourceRect.Bottom, precision: 2);
    }

    [Fact]
    public void ComputeFitRects_Stretch_UsesFullSourceAndFullDest()
    {
        var result = ScreenCastGeometry.ComputeFitRects(2560, 1440, 320, 240, ScreenCastFitMode.Stretch);

        Assert.Equal(new SKRect(0, 0, 2560, 1440), result.SourceRect);
        Assert.Equal(new SKRect(0, 0, 320, 240), result.DestRect);
    }

    [Fact]
    public void ComputeFitRects_Exact4By3Source_MatchesFullCanvasAcrossAllFitModes()
    {
        foreach (var mode in Enum.GetValues<ScreenCastFitMode>())
        {
            var result = ScreenCastGeometry.ComputeFitRects(640, 480, 320, 240, mode);
            Assert.Equal(new SKRect(0, 0, 640, 480), result.SourceRect);
            Assert.Equal(new SKRect(0, 0, 320, 240), result.DestRect);
        }
    }

    [Fact]
    public void ComputeSelectionRegion_Locked4By3_EnforcesAspectRatioAndBounds()
    {
        // Dragging bottom-right from (100, 100) to (500, 200): width=400 dominates -> height=300
        var region = ScreenCastGeometry.ComputeSelectionRegion(
            anchorX: 100, anchorY: 100,
            currentX: 500, currentY: 200,
            lockAspect4By3: true,
            boundsLeft: 0, boundsTop: 0, boundsWidth: 1920, boundsHeight: 1080);

        Assert.Equal(100, region.X);
        Assert.Equal(100, region.Y);
        Assert.Equal(400, region.Width);
        Assert.Equal(300, region.Height);

        // Dragging reverse (top-left) from (900, 600) to (500, 500): width=400 -> left=500, top=300, 400x300
        var rev = ScreenCastGeometry.ComputeSelectionRegion(
            anchorX: 900, anchorY: 600,
            currentX: 500, currentY: 500,
            lockAspect4By3: true,
            boundsLeft: 0, boundsTop: 0, boundsWidth: 1920, boundsHeight: 1080);

        Assert.Equal(500, rev.X);
        Assert.Equal(300, rev.Y);
        Assert.Equal(400, rev.Width);
        Assert.Equal(300, rev.Height);

        // Clamping near bottom edge: anchor (100, 900), drag right by 800 -> max height is 180 -> width clamps to 240
        var clamped = ScreenCastGeometry.ComputeSelectionRegion(
            anchorX: 100, anchorY: 900,
            currentX: 900, currentY: 1080,
            lockAspect4By3: true,
            boundsLeft: 0, boundsTop: 0, boundsWidth: 1920, boundsHeight: 1080);

        Assert.True(clamped.Y + clamped.Height <= 1080);
        Assert.True(clamped.X + clamped.Width <= 1920);
        Assert.InRange((double)clamped.Width / clamped.Height, 1.32, 1.35);
    }

    [Fact]
    public void ComputeSelectionRegion_Unlocked_AllowsFreeAspectRatio()
    {
        var region = ScreenCastGeometry.ComputeSelectionRegion(
            anchorX: 200, anchorY: 150,
            currentX: 700, currentY: 250,
            lockAspect4By3: false,
            boundsLeft: 0, boundsTop: 0, boundsWidth: 2560, boundsHeight: 1440);

        Assert.Equal(200, region.X);
        Assert.Equal(150, region.Y);
        Assert.Equal(500, region.Width);
        Assert.Equal(100, region.Height);
    }

    [Fact]
    public void ConfigService_PersistsAllScreenCastSettingsAndAutoSwitchPause()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"woof_sc_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "config.json");

        try
        {
            var svc1 = new ConfigService(cfgPath);
            svc1.Update(c =>
            {
                c.Display.ManualMode = DisplayMode.ScreenCast;
                c.AutoSwitch.Enabled = true;
                c.AutoSwitch.PausedForScreenCast = true;
                c.ScreenCast.SourceKind = ScreenCastSourceKind.Region;
                c.ScreenCast.MonitorDeviceName = @"\\.\DISPLAY2";
                c.ScreenCast.WindowTitleHint = "Discord";
                c.ScreenCast.WindowProcessHint = "Discord";
                c.ScreenCast.RegionX = 320;
                c.ScreenCast.RegionY = 180;
                c.ScreenCast.RegionWidth = 800;
                c.ScreenCast.RegionHeight = 600;
                c.ScreenCast.LockAspect4By3 = false;
                c.ScreenCast.FitMode = ScreenCastFitMode.Letterbox;
                c.ScreenCast.TargetFps = 20;
                c.ScreenCast.ShowCursor = true;
            });

            var svc2 = new ConfigService(cfgPath);
            var loaded = svc2.Current;

            Assert.Equal(DisplayMode.ScreenCast, loaded.Display.ManualMode);
            Assert.True(loaded.AutoSwitch.Enabled);
            Assert.True(loaded.AutoSwitch.PausedForScreenCast);
            Assert.Equal(ScreenCastSourceKind.Region, loaded.ScreenCast.SourceKind);
            Assert.Equal(@"\\.\DISPLAY2", loaded.ScreenCast.MonitorDeviceName);
            Assert.Equal("Discord", loaded.ScreenCast.WindowTitleHint);
            Assert.Equal("Discord", loaded.ScreenCast.WindowProcessHint);
            Assert.Equal(320, loaded.ScreenCast.RegionX);
            Assert.Equal(180, loaded.ScreenCast.RegionY);
            Assert.Equal(800, loaded.ScreenCast.RegionWidth);
            Assert.Equal(600, loaded.ScreenCast.RegionHeight);
            Assert.False(loaded.ScreenCast.LockAspect4By3);
            Assert.Equal(ScreenCastFitMode.Letterbox, loaded.ScreenCast.FitMode);
            Assert.Equal(20, loaded.ScreenCast.TargetFps);
            Assert.True(loaded.ScreenCast.ShowCursor);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AutoSwitchService_PausesWhenScreenCastIsActive_AndResumesImmediatelyWhenCleared()
    {
        var now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
        var cfg = new AppConfig();
        cfg.AutoSwitch.Enabled = true;
        cfg.AutoSwitch.PausedForScreenCast = true;
        cfg.Display.ManualMode = DisplayMode.ScreenCast;

        var activeGame = new FpsSnapshot(true, 144, "Cyberpunk2077", "ETW", now);
        var activeMusic = MediaSnapshot.Empty with
        {
            HasActiveSession = true,
            IsPlaying = true,
            Title = "Track",
            Artist = "Artist",
            SourceAppName = "Spotify"
        };

        // Even with BOTH a game and music active, Screen Cast override holds steady
        var pausedDecision = AutoSwitchService.ResolveDecision(cfg, activeGame, activeMusic, now);
        Assert.Equal(DisplayMode.ScreenCast, pausedDecision.Mode);
        Assert.Equal(AutoSwitchRuleKind.ScreenCastOverride, pausedDecision.TriggeredRule);

        // Once Auto-Switch is resumed, normal priority 1 (Gaming) takes over immediately
        cfg.AutoSwitch.PausedForScreenCast = false;
        cfg.Display.ManualMode = DisplayMode.GamingResources;

        var resumedDecision = AutoSwitchService.ResolveDecision(cfg, activeGame, activeMusic, now);
        Assert.Equal(DisplayMode.GamingResources, resumedDecision.Mode);
        Assert.Equal(AutoSwitchRuleKind.Gaming, resumedDecision.TriggeredRule);
    }

    [Fact]
    public void ScreenCaptureService_DeactivationReleasesBuffers_AndRendererHandlesStatusSafely()
    {
        using var capture = new ScreenCaptureService();
        Assert.False(capture.IsCaptureActive);
        Assert.False(capture.HasAllocatedBuffers);

        capture.SetCaptureActive(true);
        Assert.True(capture.IsCaptureActive);

        capture.SetCaptureActive(false);
        Assert.False(capture.IsCaptureActive);
        Assert.False(capture.HasAllocatedBuffers);

        // Verify LcdFrameRenderer handles WindowUnavailable and Ok statuses cleanly via fake service
        using var fakeCapture = new FakeScreenCaptureService();
        var cfg = new AppConfig();
        cfg.Display.ManualMode = DisplayMode.ScreenCast;
        cfg.ScreenCast.SourceKind = ScreenCastSourceKind.Window;

        using var renderer = new LcdFrameRenderer(
            () => HardwareSnapshot.Empty,
            () => FpsSnapshot.Empty,
            () => MediaSnapshot.Empty,
            () => WeatherSnapshot.Empty("Roma"),
            screenCaptureService: fakeCapture);

        using var surface = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(surface);

        // 1. Simulated OK frame (fills canvas green)
        fakeCapture.NextStatus = ScreenCaptureStatus.Ok;
        renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.ScreenCast, TimeSpan.FromMilliseconds(66));
        var centerOk = surface.GetPixel(160, 120);
        Assert.True(centerOk.Green > 180 && centerOk.Red < 40);

        // 2. Simulated closed/minimized window (renders clean status overlay without crashing)
        fakeCapture.NextStatus = ScreenCaptureStatus.WindowUnavailable;
        renderer.RenderFrame(canvas, 320, 240, cfg, DisplayMode.ScreenCast, TimeSpan.FromMilliseconds(66));
        var bgPixel = surface.GetPixel(4, 4);
        Assert.Equal(0x12, bgPixel.Red);
        Assert.Equal(0x0E, bgPixel.Green);
        Assert.Equal(0x1B, bgPixel.Blue);
    }

    [Fact]
    public async Task DisplayService_ActivatesAndDeactivatesScreenCaptureStrictlyOnScreenCastMode()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"woof_disp_sc_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "config.json");

        try
        {
            var configService = new ConfigService(cfgPath);
            configService.Update(c =>
            {
                c.Display.UseMockDisplay = true;
                c.AutoSwitch.Enabled = false;
                c.Display.ManualMode = DisplayMode.GamingResources;
            });

            var states = new List<bool>();
            using var fakeCapture = new FakeScreenCaptureService();
            using var renderer = new LcdFrameRenderer(
                () => HardwareSnapshot.Empty,
                () => FpsSnapshot.Empty,
                () => MediaSnapshot.Empty,
                () => WeatherSnapshot.Empty("Roma"),
                screenCaptureService: fakeCapture);

            DisplayMode currentMode = DisplayMode.GamingResources;
            using var displayService = new DisplayService(
                configService,
                renderer,
                effectiveModeResolver: () => currentMode,
                onScreenCaptureActiveChanged: active =>
                {
                    fakeCapture.SetCaptureActive(active);
                    states.Add(active);
                });

            displayService.Start();
            await Task.Delay(120);
            Assert.False(fakeCapture.IsCaptureActive);

            // Switch to ScreenCast -> capture MUST activate
            currentMode = DisplayMode.ScreenCast;
            displayService.RequestImmediateRefresh();
            await Task.Delay(180);
            Assert.True(fakeCapture.IsCaptureActive);

            // Switch back to AmbientWeather -> capture MUST deactivate immediately (0.0% CPU)
            currentMode = DisplayMode.AmbientWeather;
            displayService.RequestImmediateRefresh();
            await Task.Delay(180);
            Assert.False(fakeCapture.IsCaptureActive);
            Assert.False(fakeCapture.HasAllocatedBuffers);
            Assert.Contains(true, states);
            Assert.False(states[^1]);

            await displayService.StopAsync();
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class FakeScreenCaptureService : IScreenCaptureService
    {
        public bool IsCaptureActive { get; private set; }
        public bool HasAllocatedBuffers { get; private set; }
        public nint SelectedWindowHandle { get; set; }
        public ScreenCaptureStatus NextStatus { get; set; } = ScreenCaptureStatus.Ok;

        public IReadOnlyList<ScreenMonitorInfo> EnumerateMonitors() =>
            [new ScreenMonitorInfo(1, @"\\.\DISPLAY1", 0, 0, 2560, 1440, true)];

        public IReadOnlyList<ScreenWindowInfo> EnumerateWindows() =>
            [new ScreenWindowInfo(1234, "Test Window", "testapp")];

        public void SetCaptureActive(bool active)
        {
            IsCaptureActive = active;
            HasAllocatedBuffers = active;
        }

        public ScreenCaptureStatus CaptureToCanvas(SKCanvas targetCanvas, int dstWidth, int dstHeight, ScreenCastConfig config)
        {
            if (NextStatus == ScreenCaptureStatus.Ok)
            {
                using var paint = new SKPaint { Color = new SKColor(0x10, 0xD0, 0x40), BlendMode = SKBlendMode.Src };
                targetCanvas.DrawRect(0, 0, dstWidth, dstHeight, paint);
            }

            return NextStatus;
        }

        public void Dispose()
        {
            IsCaptureActive = false;
            HasAllocatedBuffers = false;
        }
    }
}
