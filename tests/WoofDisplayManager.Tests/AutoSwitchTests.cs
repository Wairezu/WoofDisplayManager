using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class AutoSwitchTests
{
    [Fact]
    public void ResolveEffectiveMode_WhenDisabled_AlwaysReturnsManualMode()
    {
        var cfg = new AppConfig();
        cfg.AutoSwitch.Enabled = false;
        cfg.Display.ManualMode = DisplayMode.MusicNowPlaying;

        var now = DateTime.UtcNow;
        var activeGame = new FpsSnapshot(true, 144, "Cyberpunk2077", "ETW", now);
        var mode = AutoSwitchService.ResolveEffectiveMode(cfg, activeGame, MediaSnapshot.Empty, now);

        Assert.Equal(DisplayMode.MusicNowPlaying, mode);
    }

    [Fact]
    public void ResolveEffectiveMode_WhenBothActive_RespectsConfiguredPriorities()
    {
        var cfg = new AppConfig();
        cfg.AutoSwitch.Enabled = true;
        cfg.AutoSwitch.PriorityGaming = 1;
        cfg.AutoSwitch.PriorityMusic = 2;

        var now = DateTime.UtcNow;
        var activeGame = new FpsSnapshot(true, 120, "Valorant", "ETW", now);
        var playingMusic = MediaSnapshot.Empty with { HasActiveSession = true, IsPlaying = true, Title = "Track" };

        Assert.Equal(DisplayMode.GamingResources,
            AutoSwitchService.ResolveEffectiveMode(cfg, activeGame, playingMusic, now));

        // Flip priority: music higher than gaming
        cfg.AutoSwitch.PriorityGaming = 2;
        cfg.AutoSwitch.PriorityMusic = 1;

        Assert.Equal(DisplayMode.MusicNowPlaying,
            AutoSwitchService.ResolveEffectiveMode(cfg, activeGame, playingMusic, now));
    }

    [Fact]
    public void ResolveEffectiveMode_HonorsGameIdleGracePeriod()
    {
        var cfg = new AppConfig();
        cfg.AutoSwitch.Enabled = true;
        cfg.AutoSwitch.GameIdleGraceSeconds = 5;
        cfg.AutoSwitch.FallbackMode = DisplayMode.AmbientWeather;

        var now = new DateTime(2026, 12, 16, 12, 0, 10, DateTimeKind.Utc);
        var recentlyStoppedGame = new FpsSnapshot(false, 0, "", "None", now.AddSeconds(-3));
        var longStoppedGame = new FpsSnapshot(false, 0, "", "None", now.AddSeconds(-12));

        Assert.Equal(DisplayMode.GamingResources,
            AutoSwitchService.ResolveEffectiveMode(cfg, recentlyStoppedGame, MediaSnapshot.Empty, now));
        Assert.Equal(DisplayMode.AmbientWeather,
            AutoSwitchService.ResolveEffectiveMode(cfg, longStoppedGame, MediaSnapshot.Empty, now));
    }

    [Fact]
    public void ResolveEffectiveMode_MusicOnlyAndIdleFallback()
    {
        var cfg = new AppConfig();
        cfg.AutoSwitch.Enabled = true;
        cfg.AutoSwitch.FallbackMode = DisplayMode.AmbientWeather;

        var now = DateTime.UtcNow;
        var playing = MediaSnapshot.Empty with { HasActiveSession = true, IsPlaying = true };
        var paused = MediaSnapshot.Empty with { HasActiveSession = true, IsPlaying = false };

        Assert.Equal(DisplayMode.MusicNowPlaying,
            AutoSwitchService.ResolveEffectiveMode(cfg, FpsSnapshot.Empty, playing, now));
        Assert.Equal(DisplayMode.AmbientWeather,
            AutoSwitchService.ResolveEffectiveMode(cfg, FpsSnapshot.Empty, paused, now));
    }
}
