using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Pure, deterministic Auto-Switch resolver that picks the active LCD DisplayMode
/// based on configured priorities, active game detection (with idle grace period), and media playback.
/// </summary>
public static class AutoSwitchService
{
    public static DisplayMode ResolveEffectiveMode(
        AppConfig config,
        FpsSnapshot fps,
        MediaSnapshot media,
        DateTime utcNow)
    {
        if (!config.AutoSwitch.Enabled)
            return config.Display.ManualMode;

        bool gameTrigger = config.AutoSwitch.SwitchToGamingWhenGameActive
            && IsGameConsideredActive(fps, config.AutoSwitch.GameIdleGraceSeconds, utcNow);

        bool musicTrigger = config.AutoSwitch.SwitchToMusicWhenPlaying
            && media.HasActiveSession
            && media.IsPlaying;

        if (gameTrigger && musicTrigger)
        {
            // Lower priority number wins (e.g. PriorityGaming = 1 beats PriorityMusic = 2)
            return config.AutoSwitch.PriorityGaming <= config.AutoSwitch.PriorityMusic
                ? DisplayMode.GamingResources
                : DisplayMode.MusicNowPlaying;
        }

        if (gameTrigger)
            return DisplayMode.GamingResources;

        if (musicTrigger)
            return DisplayMode.MusicNowPlaying;

        return config.AutoSwitch.FallbackMode;
    }

    public static bool IsGameConsideredActive(FpsSnapshot fps, int idleGraceSeconds, DateTime utcNow)
    {
        if (fps.IsGameActive)
            return true;

        if (idleGraceSeconds > 0 && fps.LastActiveUtc > DateTime.MinValue)
        {
            return (utcNow - fps.LastActiveUtc).TotalSeconds <= idleGraceSeconds;
        }

        return false;
    }
}
