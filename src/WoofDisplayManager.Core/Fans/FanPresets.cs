using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Fans;

public enum FanGlobalPreset
{
    Silent = 0,
    Balanced = 1,
    Performance = 2,
    FullSpeed = 3,
    BiosAuto = 4,
    AutoSmart = 5
}

/// <summary>
/// Stateful smooth transition controller for the Auto Smart global fan preset:
/// - Idle (no active game): Silent curve (~30-35% up to 55°C, ramping safely at 65°C->60%, 75°C->85%, 85°C->100%)
/// - In-Game (FpsMonitorService detects active game): smoothly blends (4s) into Performance curve
/// - Game Exit: holds Performance for 10s debounce, then smoothly blends back (4s) into Silent curve.
/// </summary>
public sealed class AutoSmartFanState
{
    public const double GameExitDebounceSeconds = 10.0;
    public const double TransitionDurationSeconds = 4.0;

    private static readonly List<FanCurvePoint> IdlePoints = FanPresets.CreateAutoSmartIdlePoints();
    private static readonly List<FanCurvePoint> GamingPoints = FanPresets.CreateAutoSmartGamingPoints();

    private DateTime _lastTickUtc = DateTime.MinValue;
    private DateTime _lastGameSeenUtc = DateTime.MinValue;
    private float _gamingBlend; // 0 = Idle (Silent), 1 = Gaming (Performance)

    public bool IsGamingProfileActive { get; private set; }
    public float GamingBlend => _gamingBlend;

    public void Reset()
    {
        _lastTickUtc = DateTime.MinValue;
        _lastGameSeenUtc = DateTime.MinValue;
        _gamingBlend = 0f;
        IsGamingProfileActive = false;
    }

    public float Update(bool isGameActive, DateTime utcNow, out bool isGamingProfileActive)
    {
        double dt = _lastTickUtc == DateTime.MinValue
            ? 0.0
            : Math.Clamp((utcNow - _lastTickUtc).TotalSeconds, 0.0, 5.0);
        _lastTickUtc = utcNow;

        if (isGameActive)
        {
            _lastGameSeenUtc = utcNow;
            IsGamingProfileActive = true;
        }
        else if (_lastGameSeenUtc != DateTime.MinValue
            && (utcNow - _lastGameSeenUtc).TotalSeconds < GameExitDebounceSeconds)
        {
            // Hold Performance during 10s post-game debounce to avoid oscillation on Alt+Tab/loading
            IsGamingProfileActive = true;
        }
        else
        {
            IsGamingProfileActive = false;
        }

        float step = dt > 0 ? (float)(dt / TransitionDurationSeconds) : 0.25f;
        float target = IsGamingProfileActive ? 1f : 0f;

        if (_gamingBlend < target)
            _gamingBlend = Math.Min(target, _gamingBlend + step);
        else if (_gamingBlend > target)
            _gamingBlend = Math.Max(target, _gamingBlend - step);

        isGamingProfileActive = IsGamingProfileActive;
        return _gamingBlend;
    }

    public float EvaluateTargetPwm(float temperatureC, float emergencyTemperatureC, out bool isEmergency)
    {
        if (temperatureC >= emergencyTemperatureC)
        {
            isEmergency = true;
            return 100f;
        }

        isEmergency = false;
        float idlePwm = FanCurveEvaluator.InterpolateSpeed(IdlePoints, temperatureC);
        float gamingPwm = FanCurveEvaluator.InterpolateSpeed(GamingPoints, temperatureC);
        float blended = idlePwm + (gamingPwm - idlePwm) * _gamingBlend;
        return Math.Clamp(blended, 0f, 100f);
    }
}

/// <summary>
/// Pure helper for global 1-click fan presets (including Auto Smart) and custom fan display name persistence.
/// </summary>
public static class FanPresets
{
    public static List<FanCurvePoint> CreateAutoSmartIdlePoints() => new()
    {
        new(30f, 30f),
        new(55f, 35f),
        new(65f, 60f),
        new(75f, 85f),
        new(85f, 100f)
    };

    public static List<FanCurvePoint> CreateAutoSmartGamingPoints() => new()
    {
        new(30f, 55f),
        new(50f, 70f),
        new(68f, 88f),
        new(78f, 100f)
    };

    public static List<FanCurvePoint> CreatePresetPoints(FanGlobalPreset preset) => preset switch
    {
        FanGlobalPreset.Silent => new List<FanCurvePoint>
        {
            new(30f, 30f),
            new(50f, 30f),
            new(65f, 45f),
            new(80f, 65f)
        },
        FanGlobalPreset.Balanced => new List<FanCurvePoint>
        {
            new(30f, 40f),
            new(50f, 55f),
            new(70f, 75f),
            new(82f, 85f)
        },
        FanGlobalPreset.Performance => CreateAutoSmartGamingPoints(),
        FanGlobalPreset.FullSpeed => new List<FanCurvePoint>
        {
            new(20f, 100f),
            new(50f, 100f),
            new(80f, 100f),
            new(100f, 100f)
        },
        FanGlobalPreset.AutoSmart => CreateAutoSmartIdlePoints(),
        _ => new List<FanCurvePoint>
        {
            new(30f, 40f),
            new(50f, 55f),
            new(70f, 75f),
            new(82f, 85f)
        }
    };

    /// <summary>
    /// Resolves the user-facing display name for a fan channel, honoring any manual rename in config.json.
    /// </summary>
    public static string ResolveDisplayName(FanConfig? config, string controlIdentifier, string hardwareName)
    {
        if (config?.CustomNames is not null
            && !string.IsNullOrWhiteSpace(controlIdentifier)
            && TryGetCustomName(config.CustomNames, controlIdentifier, out var custom)
            && !string.IsNullOrWhiteSpace(custom))
        {
            return custom.Trim();
        }

        return hardwareName;
    }

    public static bool HasCustomName(FanConfig? config, string controlIdentifier)
    {
        return config?.CustomNames is not null
            && !string.IsNullOrWhiteSpace(controlIdentifier)
            && TryGetCustomName(config.CustomNames, controlIdentifier, out var custom)
            && !string.IsNullOrWhiteSpace(custom);
    }

    /// <summary>
    /// Sets or clears a manual custom name for a fan channel (null/whitespace clears and restores hardware name).
    /// </summary>
    public static void SetCustomName(FanConfig config, string controlIdentifier, string? customName)
    {
        if (string.IsNullOrWhiteSpace(controlIdentifier))
            return;

        config.CustomNames ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Remove any case-variant key first (JSON deserialization may produce case-sensitive Dictionary)
        var existingKey = config.CustomNames.Keys.FirstOrDefault(
            k => string.Equals(k, controlIdentifier, StringComparison.OrdinalIgnoreCase));
        if (existingKey is not null)
            config.CustomNames.Remove(existingKey);

        string trimmed = customName?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(trimmed))
        {
            config.CustomNames[controlIdentifier] = trimmed;
        }

        // Also mirror onto any saved curve entry for clarity in config.json
        var curve = config.Curves.FirstOrDefault(
            c => string.Equals(c.ControlIdentifier, controlIdentifier, StringComparison.OrdinalIgnoreCase));
        if (curve is not null && !string.IsNullOrEmpty(trimmed))
        {
            curve.DisplayName = trimmed;
        }
    }

    /// <summary>
    /// Applies a global 1-click preset (including Auto Smart) across all detected fan channels (plus any previously saved curves).
    /// </summary>
    public static void ApplyGlobalPreset(
        FanConfig config,
        IEnumerable<(string ControlIdentifier, string DisplayName)> channels,
        FanGlobalPreset preset)
    {
        config.ActiveGlobalPreset = preset.ToString();
        config.AutoSmartEnabled = preset == FanGlobalPreset.AutoSmart;

        if (preset == FanGlobalPreset.BiosAuto)
        {
            config.Enabled = false;
            foreach (var curve in config.Curves)
            {
                curve.Enabled = false;
            }
            return;
        }

        config.Enabled = true;

        var knownIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, name) in channels)
        {
            if (string.IsNullOrWhiteSpace(id))
                continue;
            knownIds.Add(id);

            var curve = config.Curves.FirstOrDefault(
                c => string.Equals(c.ControlIdentifier, id, StringComparison.OrdinalIgnoreCase));
            if (curve is null)
            {
                curve = new FanCurveConfig
                {
                    ControlIdentifier = id,
                    DisplayName = ResolveDisplayName(config, id, name)
                };
                config.Curves.Add(curve);
            }

            curve.Enabled = true;
            curve.Points = CreatePresetPoints(preset);
        }

        // Also update any other already-saved curves so all channels stay consistent
        foreach (var curve in config.Curves)
        {
            if (!knownIds.Contains(curve.ControlIdentifier))
            {
                curve.Enabled = true;
                curve.Points = CreatePresetPoints(preset);
            }
        }
    }

    private static bool TryGetCustomName(Dictionary<string, string> map, string key, out string value)
    {
        if (map.TryGetValue(key, out value!))
            return true;

        foreach (var kvp in map)
        {
            if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = kvp.Value;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }
}
