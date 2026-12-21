using WoofDisplayManager.Core.Fans;
using WoofDisplayManager.Core.Models;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class HardwareCapabilitiesTests
{
    [Fact]
    public void HardwareCapabilityDetector_ClassifiesReadWriteReadOnlyAndUnsupportedSafely()
    {
        Assert.Equal(FanControlCapability.ReadWrite, HardwareCapabilityDetector.ClassifyFanCapability(writableChannels: 3, readOnlyChannels: 1));
        Assert.Equal(FanControlCapability.ReadOnly, HardwareCapabilityDetector.ClassifyFanCapability(writableChannels: 0, readOnlyChannels: 4));
        Assert.Equal(FanControlCapability.Unsupported, HardwareCapabilityDetector.ClassifyFanCapability(writableChannels: 0, readOnlyChannels: 0));
    }

    [Fact]
    public void HardwareCapabilityDetector_NormalizesMotherboardIdsAndScopedKeys()
    {
        string asusId = HardwareCapabilityDetector.NormalizeHardwareId("ASUS TUF GAMING X670E-PLUS");
        string msiId = HardwareCapabilityDetector.NormalizeHardwareId("MSI MAG B650 TOMAHAWK WIFI");

        Assert.Equal("asus-tuf-gaming-x670e-plus", asusId);
        Assert.Equal("msi-mag-b650-tomahawk-wifi", msiId);
        Assert.NotEqual(asusId, msiId);

        Assert.Equal("asus-tuf-gaming-x670e-plus::/lpc/nct6798d/control/0",
            HardwareCapabilityDetector.BuildScopedFanKey("ASUS TUF GAMING X670E-PLUS", "/lpc/nct6798d/control/0"));

        Assert.Equal("ASUS TUF GAMING X670E-PLUS#2",
            HardwareCapabilityDetector.BuildScopedArgbDeviceKey("ASUS TUF GAMING X670E-PLUS", 2));
    }

    [Fact]
    public void HardwareProfileStore_IsolatesProfilesAcrossDifferentMotherboards()
    {
        var fanConfig = new FanConfig();
        const string boardA = "ASUS TUF GAMING X670E-PLUS";
        const string boardB = "MSI MAG B650 TOMAHAWK WIFI";
        const string sharedChannelId = "/lpc/superio/control/0";

        // Configure custom name and performance curve on Motherboard A
        HardwareProfileStore.SetCustomName(fanConfig, boardA, sharedChannelId, "Radiatore AIO");
        HardwareProfileStore.ApplyGlobalPresetScoped(
            fanConfig,
            boardA,
            [(sharedChannelId, "Fan #1")],
            FanGlobalPreset.Performance);

        Assert.Equal("Radiatore AIO", HardwareProfileStore.ResolveDisplayName(fanConfig, boardA, sharedChannelId, "Fan #1"));
        Assert.NotNull(HardwareProfileStore.FindCurve(fanConfig, boardA, sharedChannelId));

        // Moving config to Motherboard B MUST NOT leak Board A's curve or custom name onto Board B's controller
        Assert.Equal("Fan #1", HardwareProfileStore.ResolveDisplayName(fanConfig, boardB, sharedChannelId, "Fan #1"));
        Assert.Null(HardwareProfileStore.FindCurve(fanConfig, boardB, sharedChannelId));
        Assert.Equal(2, fanConfig.HardwareProfiles.Count);
    }

    [Fact]
    public void HardwareProfileStore_MigratesLegacyFlatCurvesOnceToInitialMotherboard()
    {
        var legacyConfig = new FanConfig();
        legacyConfig.Curves.Add(new FanCurveConfig
        {
            ControlIdentifier = "/lpc/nct6798d/control/1",
            DisplayName = "AIO Pump",
            Enabled = true
        });
        legacyConfig.CustomNames["/lpc/nct6798d/control/1"] = "Radiatore 360";

        var migrated = HardwareProfileStore.GetOrCreateProfile(legacyConfig, "ASUS TUF GAMING X670E-PLUS");
        Assert.Single(migrated.Curves);
        Assert.Equal("Radiatore 360", HardwareProfileStore.ResolveDisplayName(legacyConfig, "ASUS TUF GAMING X670E-PLUS", "/lpc/nct6798d/control/1", "Fan #2"));

        // Second motherboard added later gets a clean isolated profile (legacy curves are NOT duplicated to it)
        var secondBoard = HardwareProfileStore.GetOrCreateProfile(legacyConfig, "Gigabyte X670 AORUS ELITE");
        Assert.Empty(secondBoard.Curves);
    }

    [Fact]
    public void HardwareCapabilitiesSnapshot_ReflectsTelemetryAndReadOnlyFallbackWithoutThrowing()
    {
        var hw = new HardwareSnapshot(52f, 20f, 44f, 12f, 14f, 32f, 43.7f, "Ryzen 7", "Radeon RX", true, DateTime.UtcNow);
        var snap = HardwareCapabilityDetector.BuildSnapshot(
            motherboardName: "Generic B550 Board",
            hw: hw,
            writableFanChannels: 0,
            readOnlyFanChannels: 3,
            isLcdConnected: false,
            isOpenRgbConnected: false,
            isWirelessBatterySupported: true);

        Assert.Equal("generic-b550-board", snap.MotherboardId);
        Assert.True(snap.HasCpuTelemetry);
        Assert.True(snap.HasGpuTelemetry);
        Assert.True(snap.HasRamTelemetry);
        Assert.Equal(FanControlCapability.ReadOnly, snap.FanCapability);
        Assert.Equal(0, snap.WritableFanChannelCount);
        Assert.Equal(3, snap.ReadOnlyFanChannelCount);
        Assert.False(snap.IsLcdConnected);
    }
}
