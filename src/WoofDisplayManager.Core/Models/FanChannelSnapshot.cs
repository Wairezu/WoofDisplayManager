namespace WoofDisplayManager.Core.Models;

public sealed record FanChannelSnapshot(
    string ControlIdentifier,
    string DisplayName,
    float CurrentPwmPercent,
    float CurrentRpm,
    float TargetPwmPercent,
    float SourceTempC,
    bool IsControlled,
    bool IsEmergencyOverride,
    bool IsSimulated,
    string OriginalName = "",
    bool IsWritable = true
);
