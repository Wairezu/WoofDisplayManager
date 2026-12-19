using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

public enum AutoSwitchRuleKind
{
    Manual = 0,
    Gaming = 1,
    Music = 2,
    Idle = 3,
    ScreenCastOverride = 4
}

public sealed record AutoSwitchDecision(
    DisplayMode Mode,
    AutoSwitchRuleKind TriggeredRule,
    int ActivePrioritySlot,
    string Detail
);

/// <summary>
/// Clean, deterministic Auto Smart resolver with fixed priority order:
///   1. Active game (including Alt+Tab exit debounce) -> Gaming Stats (even if Music is playing!)
///   2. Music playing via SMTC (when no game is active) -> Music
///   3. Idle / Default -> Ambient Weather
/// Selecting any of the 4 manual modes (Gaming Stats / Music / Ambient Weather / Screen Cast)
/// disables Auto Smart cleanly until the user clicks Auto Smart again.
/// </summary>
public static class AutoSwitchService
{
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
        // Legacy Screen Cast pause safety (if an existing config had PausedForScreenCast=true)
        if (config.AutoSwitch.PausedForScreenCast)
        {
            return new AutoSwitchDecision(
                DisplayMode.ScreenCast,
                AutoSwitchRuleKind.ScreenCastOverride,
                0,
                FormatModeLabel(DisplayMode.ScreenCast));
        }

        if (!config.AutoSwitch.Enabled)
        {
            return new AutoSwitchDecision(
                config.Display.ManualMode,
                AutoSwitchRuleKind.Manual,
                0,
                FormatModeLabel(config.Display.ManualMode));
        }

        // Priority 1 (Highest): Active game -> Gaming Stats (ALWAYS wins over Music!)
        if (IsGameConsideredActive(fps, config.AutoSwitch.GameIdleGraceSeconds, utcNow))
        {
            string proc = string.IsNullOrWhiteSpace(fps.ActiveProcessName)
                ? "3D"
                : fps.ActiveProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? fps.ActiveProcessName
                    : $"{fps.ActiveProcessName}.exe";
            return new AutoSwitchDecision(DisplayMode.GamingResources, AutoSwitchRuleKind.Gaming, 1, proc);
        }

        // Priority 2: Music playing (only when no game is active) -> Music
        if (media.HasActiveSession && media.IsPlaying)
        {
            string app = !string.IsNullOrWhiteSpace(media.SourceAppName)
                ? media.SourceAppName
                : !string.IsNullOrWhiteSpace(media.Artist) ? media.Artist : "SMTC";
            return new AutoSwitchDecision(DisplayMode.MusicNowPlaying, AutoSwitchRuleKind.Music, 2, app);
        }

        // Priority 3 (Idle / Default): Ambient Weather (never duplicates Music on Idle)
        return new AutoSwitchDecision(
            DisplayMode.AmbientWeather,
            AutoSwitchRuleKind.Idle,
            3,
            FormatModeLabel(DisplayMode.AmbientWeather));
    }

    public static bool IsGameConsideredActive(FpsSnapshot fps, int graceSeconds, DateTime utcNow)
    {
        if (fps.IsGameActive)
            return true;

        int clampedGrace = Math.Clamp(graceSeconds, 0, 15);
        return clampedGrace > 0
            && fps.LastActiveUtc != DateTime.MinValue
            && (utcNow - fps.LastActiveUtc).TotalSeconds < clampedGrace;
    }

    public static string FormatModeLabel(DisplayMode mode) => mode switch
    {
        DisplayMode.GamingResources => "Gaming Stats",
        DisplayMode.MusicNowPlaying => "Music",
        DisplayMode.AmbientWeather => "Ambient Weather",
        DisplayMode.ScreenCast => "Screen Cast",
        _ => mode.ToString()
    };
}
