using System.Text;

namespace WoofDisplayManager.Core.Models;

public enum FanControlCapability
{
    Unsupported = 0,
    ReadOnly = 1,
    ReadWrite = 2
}

/// <summary>
/// Runtime hardware capability summary used to gracefully adapt UI and services
/// across arbitrary Windows PC configurations (not restricted to a single motherboard or vendor).
/// </summary>
public sealed record HardwareCapabilitiesSnapshot(
    string MotherboardId,
    string MotherboardName,
    bool HasCpuTelemetry,
    bool HasGpuTelemetry,
    bool HasRamTelemetry,
    FanControlCapability FanCapability,
    int WritableFanChannelCount,
    int ReadOnlyFanChannelCount,
    bool IsLcdConnected,
    bool IsOpenRgbConnected,
    bool IsWirelessBatterySupported)
{
    public static HardwareCapabilitiesSnapshot Empty { get; } = new(
        MotherboardId: "unknown-board",
        MotherboardName: "Unknown Motherboard",
        HasCpuTelemetry: false,
        HasGpuTelemetry: false,
        HasRamTelemetry: false,
        FanCapability: FanControlCapability.Unsupported,
        WritableFanChannelCount: 0,
        ReadOnlyFanChannelCount: 0,
        IsLcdConnected: false,
        IsOpenRgbConnected: false,
        IsWirelessBatterySupported: false);
}

/// <summary>
/// Pure helper for building stable hardware identifiers and evaluating system capabilities.
/// </summary>
public static class HardwareCapabilityDetector
{
    public static string NormalizeHardwareId(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return "unknown-board";

        var sb = new StringBuilder(rawName.Length);
        bool lastDash = false;
        foreach (char ch in rawName.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
                lastDash = false;
            }
            else if (!lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }
        }

        string normalized = sb.ToString().Trim('-');
        return string.IsNullOrWhiteSpace(normalized) ? "unknown-board" : normalized;
    }

    public static FanControlCapability ClassifyFanCapability(int writableChannels, int readOnlyChannels)
    {
        if (writableChannels > 0)
            return FanControlCapability.ReadWrite;

        if (readOnlyChannels > 0)
            return FanControlCapability.ReadOnly;

        return FanControlCapability.Unsupported;
    }

    public static string BuildScopedFanKey(string? motherboardId, string channelId)
    {
        string board = NormalizeHardwareId(motherboardId);
        return $"{board}::{channelId.Trim()}";
    }

    public static string BuildScopedArgbDeviceKey(string? deviceName, int deviceIndex)
    {
        string name = string.IsNullOrWhiteSpace(deviceName) ? "unknown-device" : deviceName.Trim();
        return $"{name}#{deviceIndex}";
    }

    public static HardwareCapabilitiesSnapshot BuildSnapshot(
        string? motherboardName,
        HardwareSnapshot hw,
        int writableFanChannels,
        int readOnlyFanChannels,
        bool isLcdConnected,
        bool isOpenRgbConnected,
        bool isWirelessBatterySupported)
    {
        string boardName = string.IsNullOrWhiteSpace(motherboardName) ? "Unknown Motherboard" : motherboardName.Trim();
        string boardId = NormalizeHardwareId(boardName);
        var fanCap = ClassifyFanCapability(writableFanChannels, readOnlyFanChannels);

        return new HardwareCapabilitiesSnapshot(
            MotherboardId: boardId,
            MotherboardName: boardName,
            HasCpuTelemetry: hw.HasHardwareData && (hw.CpuTempC > 0 || hw.CpuLoadPercent > 0 || !string.IsNullOrWhiteSpace(hw.CpuName)),
            HasGpuTelemetry: hw.HasHardwareData && (hw.GpuTempC > 0 || hw.GpuLoadPercent > 0 || !string.IsNullOrWhiteSpace(hw.GpuName)),
            HasRamTelemetry: hw.HasHardwareData && hw.RamTotalGb > 0,
            FanCapability: fanCap,
            WritableFanChannelCount: Math.Max(0, writableFanChannels),
            ReadOnlyFanChannelCount: Math.Max(0, readOnlyFanChannels),
            IsLcdConnected: isLcdConnected,
            IsOpenRgbConnected: isOpenRgbConnected,
            IsWirelessBatterySupported: isWirelessBatterySupported);
    }
}
