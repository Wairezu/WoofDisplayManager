using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

public enum AutoSwitchRuleKind
{
    Manual = 0,
    Gaming = 1,
    Music = 2,
    Idle = 3
}

public sealed record AutoSwitchDecision(
    DisplayMode Mode,
    AutoSwitchRuleKind TriggeredRule,
    int ActivePrioritySlot,
    string Detail
);

/// <summary>
/// Pure, deterministic 3-priority Auto-Switch resolver that picks the active LCD DisplayMode
/// based on user-ordered priorities (Gaming, Music, Idle Fallback), active game detection
/// with Alt+Tab debounce grace period, and media playback.
/// </summary>
public static class AutoSwitchService
{
    public static IReadOnlyList<AutoSwitchRuleKind> GetOrderedRules(AutoSwitchConfig cfg)
    {
        var entries = new (AutoSwitchRuleKind Rule, int Priority, int TieBreak)[]
        {
            (AutoSwitchRuleKind.Gaming, cfg.PriorityGaming, 0),
            (AutoSwitchRuleKind.Music, cfg.PriorityMusic, 1),
            (AutoSwitchRuleKind.Idle, cfg.PriorityIdle, 2)
        };

        return entries
            .OrderBy(e => e.Priority)
            .ThenBy(e => e.TieBreak)
            .Select(e => e.Rule)
            .ToArray();
    }

    public static void ApplyOrderedRules(AutoSwitchConfig cfg, IReadOnlyList<AutoSwitchRuleKind> ordered)
    {
        int slot = 1;
        foreach (var rule in ordered)
        {
            switch (rule)
            {
                case AutoSwitchRuleKind.Gaming: cfg.PriorityGaming = slot++; break;
                case AutoSwitchRuleKind.Music: cfg.PriorityMusic = slot++; break;
                case AutoSwitchRuleKind.Idle: cfg.PriorityIdle = slot++; break;
            }
        }
    }

    public static DisplayMode ResolveEffectiveMode(
        AppConfig config,
        FpsSnapshot fps,
        MediaSnapshot media,
        DateTime utcNow) =>
        ResolveDecision(config, fps, media, utcNow).Mode;

    public static AutoSwitchDecision ResolveDecision(
        AppConfig config,
        FpsSnapshot fps,
        MediaSnapshot media,
        DateTime utcNow)
    {
        if (!config.AutoSwitch.Enabled)
        {
            return new AutoSwitchDecision(
                config.Display.ManualMode,
                AutoSwitchRuleKind.Manual,
                0,
                FormatModeLabel(config.Display.ManualMode));
        }

        bool gameTrigger = config.AutoSwitch.SwitchToGamingWhenGameActive
            && IsGameConsideredActive(fps, config.AutoSwitch.GameIdleGraceSeconds, utcNow);

        bool musicTrigger = config.AutoSwitch.SwitchToMusicWhenPlaying
            && media.HasActiveSession
            && media.IsPlaying;

        var ordered = GetOrderedRules(config.AutoSwitch);
        for (int i = 0; i < ordered.Count; i++)
        {
            int prioritySlot = i + 1;
            switch (ordered[i])
            {
                case AutoSwitchRuleKind.Gaming when gameTrigger:
                {
                    string proc = string.IsNullOrWhiteSpace(fps.ActiveProcessName)
                        ? "3D"
                        : fps.ActiveProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                            ? fps.ActiveProcessName
                            : $"{fps.ActiveProcessName}.exe";
                    return new AutoSwitchDecision(DisplayMode.GamingResources, AutoSwitchRuleKind.Gaming, prioritySlot, proc);
                }

                case AutoSwitchRuleKind.Music when musicTrigger:
                {
                    string app = !string.IsNullOrWhiteSpace(media.SourceAppName)
                        ? media.SourceAppName
                        : !string.IsNullOrWhiteSpace(media.Artist) ? media.Artist : "SMTC";
                    return new AutoSwitchDecision(DisplayMode.MusicNowPlaying, AutoSwitchRuleKind.Music, prioritySlot, app);
                }

                case AutoSwitchRuleKind.Idle:
                    return new AutoSwitchDecision(
                        config.AutoSwitch.FallbackMode,
                        AutoSwitchRuleKind.Idle,
                        prioritySlot,
                        FormatModeLabel(config.AutoSwitch.FallbackMode));
            }
        }

        return new AutoSwitchDecision(
            config.AutoSwitch.FallbackMode,
            AutoSwitchRuleKind.Idle,
            3,
            FormatModeLabel(config.AutoSwitch.FallbackMode));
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

    private static string FormatModeLabel(DisplayMode mode) => mode switch
    {
        DisplayMode.GamingResources => "Gaming & Risorse",
        DisplayMode.MusicNowPlaying => "Music Now Playing",
        DisplayMode.AmbientWeather => "Ambient & Meteo",
        _ => mode.ToString()
    };
}
