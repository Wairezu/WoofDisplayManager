using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering;

/// <summary>
/// Controls decorative visual animation cost without ever altering hardware monitoring,
/// fan curves, thermal fail-safes, or live Gaming Stats telemetry.
/// </summary>
public enum RenderPerformanceMode
{
    Desktop = 0,
    Gaming = 1
}

/// <summary>
/// Stateful resolver converting existing FpsSnapshot game detection (ETW / RTSS, zero DLL injection)
/// into <see cref="RenderPerformanceMode"/> with hysteresis to avoid Desktop/Gaming flapping on Alt+Tab.
/// </summary>
public sealed class PerformanceModeTracker
{
    private DateTime _lastGameSeenUtc = DateTime.MinValue;

    public RenderPerformanceMode CurrentMode { get; private set; } = RenderPerformanceMode.Desktop;

    public bool AllowDecorativeThemeAnimations => CurrentMode == RenderPerformanceMode.Desktop;

    public RenderPerformanceMode Update(FpsSnapshot fps, int exitGraceSeconds, DateTime utcNow)
    {
        if (fps.IsGameActive)
        {
            _lastGameSeenUtc = utcNow;
            CurrentMode = RenderPerformanceMode.Gaming;
            return CurrentMode;
        }

        int clampedGrace = Math.Clamp(exitGraceSeconds, 0, 15);
        if (CurrentMode == RenderPerformanceMode.Gaming
            && clampedGrace > 0
            && (utcNow - _lastGameSeenUtc) < TimeSpan.FromSeconds(clampedGrace))
        {
            return RenderPerformanceMode.Gaming;
        }

        CurrentMode = RenderPerformanceMode.Desktop;
        return CurrentMode;
    }

    public void Reset()
    {
        _lastGameSeenUtc = DateTime.MinValue;
        CurrentMode = RenderPerformanceMode.Desktop;
    }
}
