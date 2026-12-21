using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Fans;

/// <summary>
/// Manages motherboard-scoped fan curves and custom fan channel names so moving a config
/// to a different motherboard/PC never applies curves or names to mismatched SuperIO headers.
/// Transparently migrates legacy flat FanConfig.Curves / CustomNames into the initial board profile.
/// </summary>
public static class HardwareProfileStore
{
    public static FanHardwareProfile GetOrCreateProfile(FanConfig fanConfig, string? motherboardId)
    {
        string boardKey = HardwareCapabilityDetector.NormalizeHardwareId(motherboardId);

        if (fanConfig.HardwareProfiles.TryGetValue(boardKey, out var existing))
        {
            fanConfig.LastMotherboardId = boardKey;
            return existing;
        }

        var profile = new FanHardwareProfile
        {
            MotherboardId = boardKey
        };

        // Transparent one-time migration for upgrades from pre-v1.0 configs on the SAME machine:
        // only migrate flat Curves/CustomNames if no hardware profile existed yet.
        if (fanConfig.HardwareProfiles.Count == 0
            && string.IsNullOrWhiteSpace(fanConfig.LastMotherboardId)
            && (fanConfig.Curves.Count > 0 || fanConfig.CustomNames.Count > 0))
        {
            foreach (var curve in fanConfig.Curves)
            {
                profile.Curves.Add(CloneCurve(curve));
            }

            foreach (var kv in fanConfig.CustomNames)
            {
                profile.CustomNames[kv.Key] = kv.Value;
            }
        }

        fanConfig.HardwareProfiles[boardKey] = profile;
        fanConfig.LastMotherboardId = boardKey;
        return profile;
    }

    public static FanCurveConfig? FindCurve(FanConfig fanConfig, string? motherboardId, string channelId)
    {
        var profile = GetOrCreateProfile(fanConfig, motherboardId);
        return profile.Curves.FirstOrDefault(
            c => c.ControlIdentifier.Equals(channelId, StringComparison.OrdinalIgnoreCase));
    }

    public static FanCurveConfig GetOrCreateCurve(
        FanConfig fanConfig,
        string? motherboardId,
        string channelId,
        string displayName)
    {
        var profile = GetOrCreateProfile(fanConfig, motherboardId);
        var existing = profile.Curves.FirstOrDefault(
            c => c.ControlIdentifier.Equals(channelId, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
            return existing;

        var created = new FanCurveConfig
        {
            ControlIdentifier = channelId,
            DisplayName = displayName,
            Enabled = false
        };
        profile.Curves.Add(created);
        return created;
    }

    public static string ResolveDisplayName(
        FanConfig fanConfig,
        string? motherboardId,
        string channelId,
        string defaultName)
    {
        var profile = GetOrCreateProfile(fanConfig, motherboardId);
        if (profile.CustomNames.TryGetValue(channelId, out var custom) && !string.IsNullOrWhiteSpace(custom))
            return custom.Trim();

        return defaultName;
    }

    public static bool HasCustomName(FanConfig fanConfig, string? motherboardId, string channelId)
    {
        var profile = GetOrCreateProfile(fanConfig, motherboardId);
        return profile.CustomNames.TryGetValue(channelId, out var custom) && !string.IsNullOrWhiteSpace(custom);
    }

    public static void SetCustomName(
        FanConfig fanConfig,
        string? motherboardId,
        string channelId,
        string? customName)
    {
        var profile = GetOrCreateProfile(fanConfig, motherboardId);
        if (string.IsNullOrWhiteSpace(customName))
        {
            profile.CustomNames.Remove(channelId);
        }
        else
        {
            profile.CustomNames[channelId] = customName.Trim();
        }

        // Keep legacy top-level CustomNames aligned for active board
        if (string.IsNullOrWhiteSpace(customName))
            fanConfig.CustomNames.Remove(channelId);
        else
            fanConfig.CustomNames[channelId] = customName.Trim();
    }

    public static void ApplyGlobalPresetScoped(
        FanConfig fanConfig,
        string? motherboardId,
        IEnumerable<(string ControlId, string DefaultName)> writableChannels,
        FanGlobalPreset preset)
    {
        var profile = GetOrCreateProfile(fanConfig, motherboardId);
        var channelList = writableChannels.ToList();

        // Apply via existing FanPresets logic onto a temporary view, then sync back into scoped profile
        var tempView = new FanConfig
        {
            Enabled = fanConfig.Enabled,
            AutoSmartEnabled = fanConfig.AutoSmartEnabled,
            ActiveGlobalPreset = fanConfig.ActiveGlobalPreset,
            EmergencyTemperatureC = fanConfig.EmergencyTemperatureC,
            PollIntervalMs = fanConfig.PollIntervalMs,
            Curves = profile.Curves,
            CustomNames = profile.CustomNames
        };

        FanPresets.ApplyGlobalPreset(tempView, channelList, preset);

        fanConfig.Enabled = tempView.Enabled;
        fanConfig.AutoSmartEnabled = tempView.AutoSmartEnabled;
        fanConfig.ActiveGlobalPreset = tempView.ActiveGlobalPreset;
    }

    private static FanCurveConfig CloneCurve(FanCurveConfig src) => new()
    {
        ControlIdentifier = src.ControlIdentifier,
        DisplayName = src.DisplayName,
        Enabled = src.Enabled,
        SensorSource = src.SensorSource,
        HysteresisC = src.HysteresisC,
        SmoothingFactor = src.SmoothingFactor,
        Points = src.Points.Select(p => new FanCurvePoint(p.TemperatureC, p.SpeedPercent)).ToList()
    };
}
