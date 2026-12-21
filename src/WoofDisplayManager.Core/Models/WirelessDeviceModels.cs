using System.Text.Json.Serialization;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WirelessChargingState
{
    Unknown = 0,
    Discharging = 1,
    Charging = 2,
    PluggedNotCharging = 3,
    FullyCharged = 4
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WirelessSupportLevel
{
    Unsupported = 0,
    Partial = 1,
    Full = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WirelessConnectionType
{
    Unknown = 0,
    Bluetooth = 1,
    Ble = 2,
    XInput = 3,
    UsbHid = 4
}

/// <summary>
/// Raw observation emitted by a Windows native provider (XInput, SetupAPI PnP, BLE GATT, USB-HID).
/// Only populates fields genuinely exposed by Windows or the device — never fabricates telemetry.
/// </summary>
public sealed record WirelessDeviceRawObservation(
    string RawDeviceId,
    string OriginalName,
    WirelessDeviceKind Kind,
    WirelessConnectionType ConnectionType,
    bool IsConnected,
    int? BatteryPercent,
    WirelessChargingState ChargingState,
    string Source,
    string? ContainerId = null,
    string? HardwareId = null,
    string? SerialOrMac = null,
    string? Manufacturer = null,
    string? Model = null,
    int? EstimatedRemainingMinutes = null,
    string? DiagnosticNotes = null);

/// <summary>
/// Single source of truth for a detected wireless peripheral shared across
/// Home ("Batterie dispositivi"), the dedicated "Dispositivi wireless" page,
/// and WOOF Wireless Smart Notifications.
/// </summary>
public sealed record WirelessDeviceState(
    string StableDeviceId,
    string OriginalName,
    string? CustomAlias,
    WirelessDeviceKind Kind,
    WirelessConnectionType ConnectionType,
    bool IsDetected,
    bool IsConnected,
    int? BatteryPercent,
    WirelessChargingState ChargingState,
    WirelessSupportLevel SupportLevel,
    bool IsLowBattery,
    int EffectiveLowThresholdPercent,
    string Source,
    string? Manufacturer,
    string? Model,
    string? HardwareId,
    string? ContainerId,
    int? EstimatedRemainingMinutes,
    string? DiagnosticNotes,
    DateTime LastUpdatedUtc)
{
    public string DisplayName => !string.IsNullOrWhiteSpace(CustomAlias)
        ? CustomAlias.Trim()
        : OriginalName;

    public bool HasCustomAlias => !string.IsNullOrWhiteSpace(CustomAlias);

    public bool HasBatteryLevel => BatteryPercent is >= 0 and <= 100;

    public bool HasChargingStatus => ChargingState != WirelessChargingState.Unknown;

    public bool IsActivelyCharging => ChargingState == WirelessChargingState.Charging;

    public string KindGlyph => Kind switch
    {
        WirelessDeviceKind.Controller => "🎮",
        WirelessDeviceKind.Mouse => "🖱",
        WirelessDeviceKind.Keyboard => "⌨",
        WirelessDeviceKind.Headset => "🎧",
        _ => "🔋"
    };

    public string BatteryDisplayText => HasBatteryLevel
        ? (ChargingState == WirelessChargingState.Charging ? $"{BatteryPercent!.Value}% ⚡" : $"{BatteryPercent!.Value}%")
        : "—";

    public WirelessDeviceBatteryInfo ToLegacyBatteryInfo() => new(
        DeviceId: StableDeviceId,
        Name: DisplayName,
        Kind: Kind,
        BatteryPercent: HasBatteryLevel ? BatteryPercent!.Value : -1,
        IsCharging: ChargingState is WirelessChargingState.Charging or WirelessChargingState.FullyCharged,
        Source: Source);
}
