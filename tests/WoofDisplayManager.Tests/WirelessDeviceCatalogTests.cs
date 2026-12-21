using System.Text.Json;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class WirelessDeviceCatalogTests
{
    [Fact]
    public void BuildCatalog_DeduplicatesWiredAndWirelessObservations_ByContainerId()
    {
        var cfg = new BatteryMonitorConfig { LowBatteryThresholdPercent = 20 };
        var sharedContainer = Guid.NewGuid().ToString("D");
        var now = DateTime.UtcNow;

        var raw = new List<WirelessDeviceRawObservation>
        {
            new(
                RawDeviceId: "ble:aabbccddeeff",
                OriginalName: "Logitech G Pro X Superlight",
                Kind: WirelessDeviceKind.Mouse,
                ConnectionType: WirelessConnectionType.Ble,
                IsConnected: true,
                BatteryPercent: 72,
                ChargingState: WirelessChargingState.Discharging,
                Source: "BLE GATT",
                ContainerId: sharedContainer,
                Manufacturer: "Logitech"),
            new(
                RawDeviceId: "usb:vid_046d_pid_c094",
                OriginalName: "Logitech G Pro X Superlight (USB)",
                Kind: WirelessDeviceKind.Mouse,
                ConnectionType: WirelessConnectionType.UsbHid,
                IsConnected: true,
                BatteryPercent: null,
                ChargingState: WirelessChargingState.Charging,
                Source: "USB-HID",
                ContainerId: sharedContainer,
                HardwareId: @"USB\VID_046D&PID_C094")
        };

        var catalog = WirelessDeviceCatalog.BuildCatalog(raw, cfg, now);
        Assert.Single(catalog);
        var mouse = catalog[0];
        Assert.Equal("Logitech G Pro X Superlight", mouse.OriginalName);
        Assert.Equal(72, mouse.BatteryPercent);
        Assert.Equal(WirelessChargingState.Charging, mouse.ChargingState);
        Assert.Equal(WirelessSupportLevel.Full, mouse.SupportLevel);
        Assert.False(mouse.IsLowBattery);
        Assert.Contains("BLE GATT", mouse.Source);
        Assert.Contains("USB-HID", mouse.Source);
        Assert.StartsWith("cid:", mouse.StableDeviceId);
    }

    [Fact]
    public void BuildCatalog_NeverInventsBatteryOrChargingState_WhenNotReportedByWindows()
    {
        var cfg = new BatteryMonitorConfig { LowBatteryThresholdPercent = 20 };
        var raw = new List<WirelessDeviceRawObservation>
        {
            new(
                RawDeviceId: "xinput:pad:0",
                OriginalName: "Xbox Controller #1",
                Kind: WirelessDeviceKind.Controller,
                ConnectionType: WirelessConnectionType.XInput,
                IsConnected: true,
                BatteryPercent: null,
                ChargingState: WirelessChargingState.Unknown,
                Source: "XInput")
        };

        var catalog = WirelessDeviceCatalog.BuildCatalog(raw, cfg, DateTime.UtcNow);
        Assert.Single(catalog);
        var pad = catalog[0];
        Assert.False(pad.HasBatteryLevel);
        Assert.Null(pad.BatteryPercent);
        Assert.False(pad.HasChargingStatus);
        Assert.Equal(WirelessChargingState.Unknown, pad.ChargingState);
        Assert.Equal(WirelessSupportLevel.Partial, pad.SupportLevel);
        Assert.False(pad.IsLowBattery);
        Assert.Equal("—", pad.BatteryDisplayText);
    }

    [Fact]
    public void PersistentAliases_SurviveSerializationAndDoNotCollideBetweenDevices()
    {
        var cfg = new BatteryMonitorConfig();
        var cidA = Guid.NewGuid().ToString("D");
        var cidB = Guid.NewGuid().ToString("D");

        var raw = new List<WirelessDeviceRawObservation>
        {
            new("pnp:1", "DualSense Wireless Controller", WirelessDeviceKind.Controller, WirelessConnectionType.Bluetooth, true, 80, WirelessChargingState.Discharging, "Bluetooth/PnP", ContainerId: cidA),
            new("pnp:2", "DualSense Wireless Controller", WirelessDeviceKind.Controller, WirelessConnectionType.Bluetooth, true, 45, WirelessChargingState.Charging, "Bluetooth/PnP", ContainerId: cidB)
        };

        var initial = WirelessDeviceCatalog.BuildCatalog(raw, cfg, DateTime.UtcNow);
        Assert.Equal(2, initial.Count);
        Assert.NotEqual(initial[0].StableDeviceId, initial[1].StableDeviceId);

        // Rename only device A
        string idA = initial.First(d => d.BatteryPercent == 80).StableDeviceId;
        string idB = initial.First(d => d.BatteryPercent == 45).StableDeviceId;
        WirelessDeviceCatalog.SetAlias(cfg, idA, "Controller Nero");

        // Round-trip via JSON (simulating app restart & Windows reboot)
        string json = JsonSerializer.Serialize(cfg);
        var reloadedCfg = JsonSerializer.Deserialize<BatteryMonitorConfig>(json)!;

        var afterRestart = WirelessDeviceCatalog.BuildCatalog(raw, reloadedCfg, DateTime.UtcNow);
        var devA = afterRestart.First(d => d.StableDeviceId == idA);
        var devB = afterRestart.First(d => d.StableDeviceId == idB);

        Assert.Equal("Controller Nero", devA.DisplayName);
        Assert.True(devA.HasCustomAlias);
        Assert.Equal("DualSense Wireless Controller", devA.OriginalName);

        Assert.Equal("DualSense Wireless Controller", devB.DisplayName);
        Assert.False(devB.HasCustomAlias);

        // Reset restores original name cleanly
        WirelessDeviceCatalog.ResetAlias(reloadedCfg, idA);
        var afterReset = WirelessDeviceCatalog.BuildCatalog(raw, reloadedCfg, DateTime.UtcNow);
        Assert.Equal("DualSense Wireless Controller", afterReset.First(d => d.StableDeviceId == idA).DisplayName);
    }

    [Theory]
    [InlineData(0x30, 55, WirelessChargingState.Charging)]           // bits 4..5 = 3 (Charging)
    [InlineData(0x30, 100, WirelessChargingState.FullyCharged)]      // Charging + 100% -> FullyCharged
    [InlineData(0x28, 80, WirelessChargingState.PluggedNotCharging)] // charging=2 (NotCharging), discharging=2 (NotDischarging)
    [InlineData(0x28, 100, WirelessChargingState.FullyCharged)]      // PluggedNotCharging + 100% -> FullyCharged
    [InlineData(0x0C, 65, WirelessChargingState.Discharging)]        // discharging=3 (Discharging)
    [InlineData(0x00, 65, WirelessChargingState.Unknown)]            // Unknown bits -> NEVER fabricate Charging
    public void DecodeBleBatteryPowerState_MapsAllOfficialBitfieldsAccurately(
        byte rawByte, int batteryPercent, WirelessChargingState expected)
    {
        Assert.Equal(expected, WirelessBatteryService.DecodeBleBatteryPowerState(rawByte, batteryPercent));
    }
}
