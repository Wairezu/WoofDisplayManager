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
    public void AutoSmart_GameAndMusicBothActive_AlwaysStaysOnGamingStats()
    {
        var cfg = new AppConfig();
        cfg.AutoSwitch.Enabled = true;

        var now = DateTime.UtcNow;
        var activeGame = new FpsSnapshot(true, 120, "Valorant", "ETW", now);
        var playingMusic = MediaSnapshot.Empty with { HasActiveSession = true, IsPlaying = true, Title = "Track", SourceAppName = "Spotify" };

        var decision = AutoSwitchService.ResolveDecision(cfg, activeGame, playingMusic, now);
        Assert.Equal(DisplayMode.GamingResources, decision.Mode);
        Assert.Equal(AutoSwitchRuleKind.Gaming, decision.TriggeredRule);
        Assert.Equal(1, decision.ActivePrioritySlot);
    }

    [Fact]
    public void AutoSmart_MusicWithoutGame_SwitchesToMusic_AndIdleSwitchesToAmbientWeather()
    {
        var cfg = new AppConfig();
        cfg.AutoSwitch.Enabled = true;

        var now = new DateTime(2026, 12, 19, 12, 0, 10, DateTimeKind.Utc);
        var noGame = FpsSnapshot.Empty;
        var playingMusic = MediaSnapshot.Empty with { HasActiveSession = true, IsPlaying = true, Title = "Nightcall", SourceAppName = "Spotify" };
        var pausedMusic = playingMusic with { IsPlaying = false };

        // Priority 2: Music playing without active game -> Music
        var musicDecision = AutoSwitchService.ResolveDecision(cfg, noGame, playingMusic, now);
        Assert.Equal(DisplayMode.MusicNowPlaying, musicDecision.Mode);
        Assert.Equal(AutoSwitchRuleKind.Music, musicDecision.TriggeredRule);
        Assert.Equal(2, musicDecision.ActivePrioritySlot);

        // Priority 3: Idle (no game, no playing music) -> ALWAYS Ambient Weather (never duplicates Music)
        var idleDecision = AutoSwitchService.ResolveDecision(cfg, noGame, pausedMusic, now);
        Assert.Equal(DisplayMode.AmbientWeather, idleDecision.Mode);
        Assert.Equal(AutoSwitchRuleKind.Idle, idleDecision.TriggeredRule);
        Assert.Equal(3, idleDecision.ActivePrioritySlot);
    }

    [Fact]
    public void ResolveEffectiveMode_HonorsGameIdleGracePeriod()
    {
        var cfg = new AppConfig();
        cfg.AutoSwitch.Enabled = true;
        cfg.AutoSwitch.GameIdleGraceSeconds = 5;

        var now = new DateTime(2026, 12, 19, 12, 0, 10, DateTimeKind.Utc);
        var recentlyStoppedGame = new FpsSnapshot(false, 0, "Cyberpunk2077", "None", now.AddSeconds(-3));
        var longStoppedGame = new FpsSnapshot(false, 0, "", "None", now.AddSeconds(-12));

        Assert.Equal(DisplayMode.GamingResources,
            AutoSwitchService.ResolveEffectiveMode(cfg, recentlyStoppedGame, MediaSnapshot.Empty, now));
        Assert.Equal(DisplayMode.AmbientWeather,
            AutoSwitchService.ResolveEffectiveMode(cfg, longStoppedGame, MediaSnapshot.Empty, now));
    }

    [Fact]
    public void FpsMonitorService_FiltersOutDesktopBrowsersAndWoofDisplayHub()
    {
        Assert.True(FpsMonitorService.IsIgnoredProcess("explorer"));
        Assert.True(FpsMonitorService.IsIgnoredProcess("dwm.exe"));
        Assert.True(FpsMonitorService.IsIgnoredProcess("chrome"));
        Assert.True(FpsMonitorService.IsIgnoredProcess("msedge"));
        Assert.True(FpsMonitorService.IsIgnoredProcess("WoofDisplayHub"));
        Assert.True(FpsMonitorService.IsIgnoredProcess("WoofDisplayManager"));
        Assert.False(FpsMonitorService.IsIgnoredProcess("Cyberpunk2077"));
        Assert.False(FpsMonitorService.IsIgnoredProcess("VALORANT-Win64-Shipping"));
    }
}
