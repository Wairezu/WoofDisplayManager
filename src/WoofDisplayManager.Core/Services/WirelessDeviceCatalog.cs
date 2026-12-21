using System.Text;
using System.Text.RegularExpressions;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Pure, deterministic catalog &amp; deduplication engine for wireless devices.
/// Combines observations from XInput, SetupAPI PnP, BLE GATT, and USB-HID into unified
/// <see cref="WirelessDeviceState"/> records without ever inventing battery % or charging states.
/// </summary>
public static class WirelessDeviceCatalog
{
    private static readonly Regex VidPidRegex = new(
        @"VID_([0-9A-Fa-f]{4}).*?PID_([0-9A-Fa-f]{4})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static IReadOnlyList<WirelessDeviceState> BuildCatalog(
        IReadOnlyList<WirelessDeviceRawObservation> observations,
        BatteryMonitorConfig config,
        DateTime utcNow)
    {
        if (observations.Count == 0)
            return Array.Empty<WirelessDeviceState>();

        var groups = new List<MergedBucket>();

        foreach (var obs in observations)
        {
            string cleanName = CleanName(obs.OriginalName);
            if (string.IsNullOrWhiteSpace(cleanName))
                continue;

            var normalizedObs = obs with { OriginalName = cleanName };
            var existing = FindMatchingBucket(groups, normalizedObs);
            if (existing is not null)
            {
                existing.Merge(normalizedObs);
            }
            else
            {
                groups.Add(new MergedBucket(normalizedObs));
            }
        }

        int globalThreshold = Math.Clamp(config.LowBatteryThresholdPercent, 5, 40);
        var results = new List<WirelessDeviceState>(groups.Count);

        foreach (var bucket in groups)
        {
            string stableId = bucket.ComputeStableDeviceId();

            string? alias = null;
            if (config.DeviceAliases.TryGetValue(stableId, out var savedAlias) && !string.IsNullOrWhiteSpace(savedAlias))
            {
                alias = savedAlias.Trim();
            }

            int effectiveThreshold = globalThreshold;
            if (config.DeviceNotificationOverrides.TryGetValue(stableId, out var devRule)
                && devRule.LowBatteryThresholdOverride.HasValue)
            {
                effectiveThreshold = Math.Clamp(devRule.LowBatteryThresholdOverride.Value, 5, 40);
            }

            int? battery = bucket.BatteryPercent is >= 0 and <= 100 ? bucket.BatteryPercent : null;
            var charging = bucket.ChargingState;

            // Never fabricate Charging state from USB presence alone.
            // Only normalize to FullyCharged if charging state is explicitly Charging/PluggedNotCharging at 100%
            // or already reported as FullyCharged by Windows/device.
            var supportLevel = ClassifySupportLevel(battery.HasValue, charging != WirelessChargingState.Unknown, bucket.IsConnected);

            bool isLow = battery.HasValue
                && battery.Value <= effectiveThreshold
                && charging is not WirelessChargingState.Charging
                && charging is not WirelessChargingState.FullyCharged;

            results.Add(new WirelessDeviceState(
                StableDeviceId: stableId,
                OriginalName: bucket.OriginalName,
                CustomAlias: alias,
                Kind: bucket.Kind,
                ConnectionType: bucket.ConnectionType,
                IsDetected: true,
                IsConnected: bucket.IsConnected,
                BatteryPercent: battery,
                ChargingState: charging,
                SupportLevel: supportLevel,
                IsLowBattery: isLow,
                EffectiveLowThresholdPercent: effectiveThreshold,
                Source: bucket.BuildSourceSummary(),
                Manufacturer: bucket.Manufacturer,
                Model: bucket.Model,
                HardwareId: bucket.HardwareId,
                ContainerId: bucket.ContainerId,
                EstimatedRemainingMinutes: bucket.EstimatedRemainingMinutes,
                DiagnosticNotes: bucket.BuildDiagnosticNotes(),
                LastUpdatedUtc: utcNow));
        }

        return results
            .OrderByDescending(d => d.IsConnected)
            .ThenByDescending(d => d.HasBatteryLevel)
            .ThenBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static WirelessSupportLevel ClassifySupportLevel(bool hasBattery, bool hasChargingStatus, bool isConnected)
    {
        if (hasBattery && hasChargingStatus)
            return WirelessSupportLevel.Full;

        if (hasBattery || isConnected)
            return WirelessSupportLevel.Partial;

        return WirelessSupportLevel.Unsupported;
    }

    public static string? ExtractVidPidKey(string? hardwareId)
    {
        if (string.IsNullOrWhiteSpace(hardwareId))
            return null;

        var m = VidPidRegex.Match(hardwareId);
        return m.Success ? $"{m.Groups[1].Value.ToUpperInvariant()}:{m.Groups[2].Value.ToUpperInvariant()}" : null;
    }

    public static string NormalizeToken(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var sb = new StringBuilder(text.Length);
        bool prevDash = false;
        foreach (char c in text.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
                prevDash = false;
            }
            else if (!prevDash && sb.Length > 0)
            {
                sb.Append('-');
                prevDash = true;
            }
        }
        return sb.ToString().Trim('-');
    }

    public static void SetAlias(BatteryMonitorConfig config, string stableDeviceId, string? customAlias)
    {
        if (string.IsNullOrWhiteSpace(stableDeviceId))
            return;

        if (string.IsNullOrWhiteSpace(customAlias))
            config.DeviceAliases.Remove(stableDeviceId);
        else
            config.DeviceAliases[stableDeviceId] = customAlias.Trim();
    }

    public static void ResetAlias(BatteryMonitorConfig config, string stableDeviceId)
    {
        if (string.IsNullOrWhiteSpace(stableDeviceId))
            return;

        config.DeviceAliases.Remove(stableDeviceId);
    }

    private static string CleanName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        string s = raw.Trim();
        string[] suffixes =
        [
            " Hands-Free AG Audio",
            " Hands-Free",
            " Stereo",
            " Avrcp Transport",
            " Battery Service",
            " (Wired)",
            " (USB)"
        ];
        foreach (var suffix in suffixes)
        {
            if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                s = s[..^suffix.Length].Trim();
        }
        return s;
    }

    private static bool IsUsableContainerId(string? containerId)
    {
        if (string.IsNullOrWhiteSpace(containerId))
            return false;

        string trimmed = containerId.Trim().Trim('{', '}');
        return Guid.TryParse(trimmed, out var g) && g != Guid.Empty;
    }

    private static MergedBucket? FindMatchingBucket(List<MergedBucket> buckets, WirelessDeviceRawObservation obs)
    {
        bool hasContainer = IsUsableContainerId(obs.ContainerId);
        string? obsVidPid = ExtractVidPidKey(obs.HardwareId);
        string obsNormName = NormalizeToken(obs.OriginalName);

        foreach (var b in buckets)
        {
            bool bHasContainer = IsUsableContainerId(b.ContainerId);
            if (hasContainer && bHasContainer)
            {
                // Identical ContainerId -> definite physical match; distinct ContainerIds -> definite distinct physical devices
                if (string.Equals(b.ContainerId!.Trim().Trim('{', '}'), obs.ContainerId!.Trim().Trim('{', '}'), StringComparison.OrdinalIgnoreCase))
                    return b;
                continue;
            }

            bool obsHasSerial = !string.IsNullOrWhiteSpace(obs.SerialOrMac);
            bool bHasSerial = !string.IsNullOrWhiteSpace(b.SerialOrMac);
            if (obsHasSerial && bHasSerial)
            {
                if (string.Equals(b.SerialOrMac!.Trim(), obs.SerialOrMac!.Trim(), StringComparison.OrdinalIgnoreCase))
                    return b;
                continue;
            }

            // 3. Same VID:PID + same normalized name (e.g. wireless dongle + USB charging cable)
            if (obsVidPid is not null && b.VidPidKey is not null
                && string.Equals(obsVidPid, b.VidPidKey, StringComparison.OrdinalIgnoreCase)
                && string.Equals(obsNormName, b.NormalizedName, StringComparison.Ordinal))
            {
                return b;
            }

            // 4. Identical normalized device name + compatible kind (e.g. SetupAPI PnP + BLE GATT when one lacks ContainerId)
            if (!string.IsNullOrWhiteSpace(obsNormName)
                && string.Equals(obsNormName, b.NormalizedName, StringComparison.Ordinal)
                && (obs.Kind == b.Kind || obs.Kind == WirelessDeviceKind.Other || b.Kind == WirelessDeviceKind.Other))
            {
                return b;
            }
        }

        return null;
    }

    private sealed class MergedBucket
    {
        private readonly HashSet<string> _sources = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _diagnostics = new();

        public string RawDeviceId { get; private set; }
        public string OriginalName { get; private set; }
        public string NormalizedName { get; private set; }
        public WirelessDeviceKind Kind { get; private set; }
        public WirelessConnectionType ConnectionType { get; private set; }
        public bool IsConnected { get; private set; }
        public int? BatteryPercent { get; private set; }
        public WirelessChargingState ChargingState { get; private set; }
        public string? ContainerId { get; private set; }
        public string? HardwareId { get; private set; }
        public string? VidPidKey { get; private set; }
        public string? SerialOrMac { get; private set; }
        public string? Manufacturer { get; private set; }
        public string? Model { get; private set; }
        public int? EstimatedRemainingMinutes { get; private set; }

        public MergedBucket(WirelessDeviceRawObservation first)
        {
            RawDeviceId = first.RawDeviceId;
            OriginalName = first.OriginalName;
            NormalizedName = NormalizeToken(first.OriginalName);
            Kind = first.Kind;
            ConnectionType = first.ConnectionType;
            IsConnected = first.IsConnected;
            BatteryPercent = first.BatteryPercent is >= 0 and <= 100 ? first.BatteryPercent : null;
            ChargingState = first.ChargingState;
            ContainerId = IsUsableContainerId(first.ContainerId) ? first.ContainerId!.Trim().Trim('{', '}').ToLowerInvariant() : null;
            HardwareId = string.IsNullOrWhiteSpace(first.HardwareId) ? null : first.HardwareId.Trim();
            VidPidKey = ExtractVidPidKey(first.HardwareId);
            SerialOrMac = string.IsNullOrWhiteSpace(first.SerialOrMac) ? null : first.SerialOrMac.Trim();
            Manufacturer = string.IsNullOrWhiteSpace(first.Manufacturer) ? null : first.Manufacturer.Trim();
            Model = string.IsNullOrWhiteSpace(first.Model) ? null : first.Model.Trim();
            EstimatedRemainingMinutes = first.EstimatedRemainingMinutes is > 0 ? first.EstimatedRemainingMinutes : null;

            if (!string.IsNullOrWhiteSpace(first.Source))
                _sources.Add(first.Source.Trim());
            if (!string.IsNullOrWhiteSpace(first.DiagnosticNotes))
                _diagnostics.Add(first.DiagnosticNotes.Trim());
        }

        public void Merge(WirelessDeviceRawObservation next)
        {
            IsConnected |= next.IsConnected;

            if (Kind == WirelessDeviceKind.Other && next.Kind != WirelessDeviceKind.Other)
                Kind = next.Kind;

            // Prefer wireless transport classification when merging wireless + USB charging observation
            if (ConnectionType is WirelessConnectionType.Unknown or WirelessConnectionType.UsbHid
                && next.ConnectionType is WirelessConnectionType.Bluetooth or WirelessConnectionType.Ble or WirelessConnectionType.XInput)
            {
                ConnectionType = next.ConnectionType;
            }

            if (!BatteryPercent.HasValue && next.BatteryPercent is >= 0 and <= 100)
                BatteryPercent = next.BatteryPercent;

            // Prefer any explicit charging state over Unknown (never overwrite Charging/FullyCharged with Unknown)
            if (ChargingState == WirelessChargingState.Unknown && next.ChargingState != WirelessChargingState.Unknown)
                ChargingState = next.ChargingState;
            else if (next.ChargingState is WirelessChargingState.Charging or WirelessChargingState.FullyCharged)
                ChargingState = next.ChargingState;

            if (ContainerId is null && IsUsableContainerId(next.ContainerId))
                ContainerId = next.ContainerId!.Trim().Trim('{', '}').ToLowerInvariant();
            if (HardwareId is null && !string.IsNullOrWhiteSpace(next.HardwareId))
            {
                HardwareId = next.HardwareId.Trim();
                VidPidKey ??= ExtractVidPidKey(HardwareId);
            }
            if (SerialOrMac is null && !string.IsNullOrWhiteSpace(next.SerialOrMac))
                SerialOrMac = next.SerialOrMac.Trim();
            if (Manufacturer is null && !string.IsNullOrWhiteSpace(next.Manufacturer))
                Manufacturer = next.Manufacturer.Trim();
            if (Model is null && !string.IsNullOrWhiteSpace(next.Model))
                Model = next.Model.Trim();
            if (!EstimatedRemainingMinutes.HasValue && next.EstimatedRemainingMinutes is > 0)
                EstimatedRemainingMinutes = next.EstimatedRemainingMinutes;

            if (!string.IsNullOrWhiteSpace(next.Source))
                _sources.Add(next.Source.Trim());
            if (!string.IsNullOrWhiteSpace(next.DiagnosticNotes) && !_diagnostics.Contains(next.DiagnosticNotes.Trim()))
                _diagnostics.Add(next.DiagnosticNotes.Trim());
        }

        public string ComputeStableDeviceId()
        {
            // Priority order guarantees aliases survive restarts, reconnections, and cable/wireless switches without collisions
            if (ContainerId is not null)
                return $"cid:{ContainerId}";
            if (SerialOrMac is not null)
                return $"id:{NormalizeToken(SerialOrMac)}";
            if (VidPidKey is not null && !string.IsNullOrWhiteSpace(NormalizedName))
                return $"hw:{VidPidKey.ToLowerInvariant()}:{NormalizedName}";
            if (!string.IsNullOrWhiteSpace(RawDeviceId))
                return RawDeviceId.Trim().ToLowerInvariant();

            return $"dev:{NormalizedName}";
        }

        public string BuildSourceSummary() => _sources.Count > 0 ? string.Join(" + ", _sources) : "Windows";

        public string? BuildDiagnosticNotes() => _diagnostics.Count > 0 ? string.Join(" | ", _diagnostics) : null;
    }
}
