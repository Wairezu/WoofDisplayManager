using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Fans;

public enum FanGlobalPreset
{
    Silent = 0,
    Balanced = 1,
    Performance = 2,
    FullSpeed = 3,
    BiosAuto = 4
}

/// <summary>
/// Pure helper for global 1-click fan presets and custom fan display name persistence.
/// </summary>
public static class FanPresets
{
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
        FanGlobalPreset.Performance => new List<FanCurvePoint>
        {
            new(30f, 55f),
            new(50f, 70f),
            new(68f, 88f),
            new(78f, 100f)
        },
        FanGlobalPreset.FullSpeed => new List<FanCurvePoint>
        {
            new(20f, 100f),
            new(50f, 100f),
            new(80f, 100f),
            new(100f, 100f)
        },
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
    /// Applies a global 1-click preset across all detected fan channels (plus any previously saved curves).
    /// </summary>
    public static void ApplyGlobalPreset(
        FanConfig config,
        IEnumerable<(string ControlIdentifier, string DisplayName)> channels,
        FanGlobalPreset preset)
    {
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
