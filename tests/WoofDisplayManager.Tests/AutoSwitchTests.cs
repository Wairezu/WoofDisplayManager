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

    [Fact]
    public void ResolveDecision_SupportsThreePriorityReorderingAndLiveDetails()
    {
        var cfg = new AppConfig();
        cfg.AutoSwitch.Enabled = true;
        cfg.AutoSwitch.GameIdleGraceSeconds = 4;
        cfg.AutoSwitch.FallbackMode = DisplayMode.AmbientWeather;

        var now = DateTime.UtcNow;
        var activeGame = new FpsSnapshot(true, 165, "Cyberpunk2077", "ETW", now);
        var playingSpotify = MediaSnapshot.Empty with
        {
            HasActiveSession = true,
            IsPlaying = true,
            Title = "Nightcall",
            Artist = "Kavinsky",
            SourceAppName = "Spotify"
        };

        // Default order: 1=Gaming, 2=Music, 3=Idle
        var d1 = AutoSwitchService.ResolveDecision(cfg, activeGame, playingSpotify, now);
        Assert.Equal(DisplayMode.GamingResources, d1.Mode);
        Assert.Equal(AutoSwitchRuleKind.Gaming, d1.TriggeredRule);
        Assert.Equal(1, d1.ActivePrioritySlot);
        Assert.Equal("Cyberpunk2077.exe", d1.Detail);

        // No game -> Priority 2 Music (Spotify)
        var d2 = AutoSwitchService.ResolveDecision(cfg, FpsSnapshot.Empty, playingSpotify, now);
        Assert.Equal(DisplayMode.MusicNowPlaying, d2.Mode);
        Assert.Equal(AutoSwitchRuleKind.Music, d2.TriggeredRule);
        Assert.Equal(2, d2.ActivePrioritySlot);
        Assert.Equal("Spotify", d2.Detail);

        // Neither game nor music -> Priority 3 Idle
        var d3 = AutoSwitchService.ResolveDecision(cfg, FpsSnapshot.Empty, MediaSnapshot.Empty, now);
        Assert.Equal(DisplayMode.AmbientWeather, d3.Mode);
        Assert.Equal(AutoSwitchRuleKind.Idle, d3.TriggeredRule);
        Assert.Equal(3, d3.ActivePrioritySlot);

        // Reorder rules: Music (1), Gaming (2), Idle (3)
        AutoSwitchService.ApplyOrderedRules(cfg.AutoSwitch, [AutoSwitchRuleKind.Music, AutoSwitchRuleKind.Gaming, AutoSwitchRuleKind.Idle]);
        var dReordered = AutoSwitchService.ResolveDecision(cfg, activeGame, playingSpotify, now);
        Assert.Equal(DisplayMode.MusicNowPlaying, dReordered.Mode);
        Assert.Equal(1, dReordered.ActivePrioritySlot);
        Assert.Equal("Spotify", dReordered.Detail);
    }

    [Fact]
    public void FpsMonitorService_ExcludesDesktopBrowsersAndWoofDisplayHub()
    {
        Assert.True(FpsMonitorService.IsIgnoredProcess("explorer.exe"));
        Assert.True(FpsMonitorService.IsIgnoredProcess("dwm"));
        Assert.True(FpsMonitorService.IsIgnoredProcess("chrome.exe"));
        Assert.True(FpsMonitorService.IsIgnoredProcess("msedge"));
        Assert.True(FpsMonitorService.IsIgnoredProcess("WoofDisplayHub.exe"));
        Assert.True(FpsMonitorService.IsIgnoredProcess("WoofDisplayManager"));

        Assert.False(FpsMonitorService.IsIgnoredProcess("Cyberpunk2077.exe"));
        Assert.False(FpsMonitorService.IsIgnoredProcess("Valorant-Win64-Shipping"));
    }

    [Fact]
    public void SystemMemoryReader_MatchesWin32StructAbiAndComputesExactRamMetrics()
    {
        // MEMORYSTATUSEX is 64 bytes on Windows (2 uints + 7 ulongs)
        Assert.Equal(64, System.Runtime.InteropServices.Marshal.SizeOf<SystemMemoryReader.MemoryStatusEx>());

        const ulong gib = 1024UL * 1024UL * 1024UL;
        var (usedGb, totalGb, loadPct) = SystemMemoryReader.ComputeMetrics(
            totalPhysBytes: 32UL * gib,
            availPhysBytes: 12UL * gib,
            memoryLoadPercent: 62);

        Assert.Equal(32f, totalGb, precision: 2);
        Assert.Equal(20f, usedGb, precision: 2);
        Assert.Equal(62f, loadPct, precision: 2);

        // Fallback calculation when dwMemoryLoad == 0
        var (_, _, fallbackPct) = SystemMemoryReader.ComputeMetrics(
            totalPhysBytes: 32UL * gib,
            availPhysBytes: 16UL * gib,
            memoryLoadPercent: 0);
        Assert.Equal(50f, fallbackPct, precision: 2);
    }
}
