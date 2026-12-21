using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;

namespace WoofDisplayManager.Core.Services;

public enum WirelessDeviceKind
{
    Other = 0,
    Controller = 1,
    Mouse = 2,
    Keyboard = 3,
    Headset = 4
}

public sealed record WirelessDeviceBatteryInfo(
    string DeviceId,
    string Name,
    WirelessDeviceKind Kind,
    int BatteryPercent,
    bool IsCharging,
    string Source)
{
    public string KindGlyph => Kind switch
    {
        WirelessDeviceKind.Controller => "🎮",
        WirelessDeviceKind.Mouse => "🖱",
        WirelessDeviceKind.Keyboard => "⌨",
        WirelessDeviceKind.Headset => "🎧",
        _ => "🔋"
    };

    public string BatteryBadge => IsCharging ? $"{BatteryPercent}% ⚡" : $"{BatteryPercent}%";
}

/// <summary>
/// Resolved visual style for the non-intrusive Wireless Low-Battery popup, synchronized with
/// the active unified Theme &amp; Style plus the user's accent / LED color.
/// </summary>
public sealed record BatteryAlertPopupStyle(
    LcdThemeStyle ThemeStyle,
    string BackgroundHex,
    string CardBackgroundHex,
    string BorderHex,
    string PrimaryAccentHex,
    string SecondaryAccentHex,
    string TextPrimaryHex,
    string TextMutedHex,
    string TrackHex,
    string BadgeForegroundHex,
    double CornerRadius,
    bool UseMonospace,
    string PrimaryFontFamily = "Segoe UI")
{
    public static BatteryAlertPopupStyle Resolve(
        LcdThemeStyle themeStyle,
        string? displayAccentHex,
        string? argbColorHex = null)
    {
        var tokens = WoofDisplayManager.Core.Rendering.Themes.WoofThemeRegistry.Resolve(themeStyle, displayAccentHex);
        var desc = tokens.ToDescriptor();
        // Blend user's ARGB LED color cleanly onto the outer rim / secondary highlight when valid
        string secondaryHex = !string.IsNullOrWhiteSpace(argbColorHex) && SKColor.TryParse(argbColorHex.Trim(), out var ledCol)
            ? LcdThemeDescriptor.ToHex(ledCol)
            : desc.SecondaryAccentHex;

        return new BatteryAlertPopupStyle(
            ThemeStyle: desc.Style,
            BackgroundHex: desc.BackgroundHex,
            CardBackgroundHex: desc.CardBackgroundHex,
            BorderHex: desc.PrimaryAccentHex,
            PrimaryAccentHex: desc.PrimaryAccentHex,
            SecondaryAccentHex: secondaryHex,
            TextPrimaryHex: desc.TextPrimaryHex,
            TextMutedHex: desc.TextMutedHex,
            TrackHex: desc.TrackColorHex,
            BadgeForegroundHex: desc.BadgeForegroundHex,
            CornerRadius: Math.Clamp(desc.CornerRadius, 2.0, 14.0),
            UseMonospace: desc.UseMonospace,
            PrimaryFontFamily: tokens.Typography.PrimaryFontFamily);
    }
}

/// <summary>
/// Pure, deterministic threshold &amp; per-device cooldown tracker (default 30 minutes)
/// preventing low-battery popup spam during gaming while re-arming automatically after charging.
/// </summary>
public sealed class BatteryAlertTracker
{
    private readonly Dictionary<string, DateTime> _lastAlertUtcByDevice = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<WirelessDeviceBatteryInfo> Evaluate(
        IReadOnlyList<WirelessDeviceBatteryInfo> devices,
        bool notificationsEnabled,
        int thresholdPercent,
        TimeSpan cooldown,
        DateTime utcNow)
    {
        if (!notificationsEnabled || devices.Count == 0)
            return Array.Empty<WirelessDeviceBatteryInfo>();

        int threshold = Math.Clamp(thresholdPercent, 5, 40);
        int rearmLevel = Math.Min(100, threshold + 10);
        var alerts = new List<WirelessDeviceBatteryInfo>();

        foreach (var dev in devices)
        {
            if (dev.BatteryPercent < 0 || dev.BatteryPercent > 100)
                continue;

            // Re-arm alert automatically if device is charging or charged comfortably above threshold
            if (dev.IsCharging || dev.BatteryPercent >= rearmLevel)
            {
                _lastAlertUtcByDevice.Remove(dev.DeviceId);
                continue;
            }

            if (dev.BatteryPercent > threshold)
                continue;

            if (_lastAlertUtcByDevice.TryGetValue(dev.DeviceId, out var lastAlertUtc)
                && (utcNow - lastAlertUtc) < cooldown)
            {
                continue;
            }

            _lastAlertUtcByDevice[dev.DeviceId] = utcNow;
            alerts.Add(dev);
        }

        return alerts;
    }

    public void Reset() => _lastAlertUtcByDevice.Clear();
}

/// <summary>
/// Ultra-lightweight native Windows wireless device battery monitor (60s polling, 0% gaming impact):
///   1. XInput wireless controllers via xinput1_4.dll (XInputGetBatteryInformation)
///   2. Bluetooth / BLE / HID PnP peripherals via SetupAPI DEVPKEY_Device_BatteryLevel
///   3. BLE GATT Battery Service (0x180F / 0x2A19) via Windows.Devices.Bluetooth.GenericAttributeProfile
/// </summary>
public sealed class WirelessBatteryService : IDisposable
{
    private readonly ConfigService _configService;
    private readonly BatteryAlertTracker _tracker = new();
    private readonly object _stateLock = new();
    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private bool _disposed;

    private IReadOnlyList<WirelessDeviceBatteryInfo> _currentDevices = Array.Empty<WirelessDeviceBatteryInfo>();

    public IReadOnlyList<WirelessDeviceBatteryInfo> CurrentDevices
    {
        get
        {
            lock (_stateLock) return _currentDevices;
        }
    }

    public event EventHandler<IReadOnlyList<WirelessDeviceBatteryInfo>>? DevicesUpdated;
    public event EventHandler<WirelessDeviceBatteryInfo>? LowBatteryAlertRaised;

    public WirelessBatteryService(ConfigService configService)
    {
        _configService = configService;
    }

    public void Start()
    {
        if (_pollTask is not null)
            return;

        _cts = new CancellationTokenSource();
        _pollTask = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    public async Task StopAsync()
    {
        if (_cts is null)
            return;

        _cts.Cancel();
        if (_pollTask is not null)
        {
            try { await _pollTask; } catch (OperationCanceledException) { /* expected */ }
        }

        _cts.Dispose();
        _cts = null;
        _pollTask = null;
    }

    public async Task<IReadOnlyList<WirelessDeviceBatteryInfo>> RefreshNowAsync(CancellationToken ct = default)
    {
        var devices = await PollAllDevicesAsync(ct);

        lock (_stateLock)
        {
            _currentDevices = devices;
        }

        DevicesUpdated?.Invoke(this, devices);

        var cfg = _configService.Current.Battery;
        var alerts = _tracker.Evaluate(
            devices,
            cfg.Enabled,
            cfg.LowBatteryThresholdPercent,
            TimeSpan.FromMinutes(Math.Clamp(cfg.AlertCooldownMinutes, 1, 120)),
            DateTime.UtcNow);

        foreach (var alert in alerts)
        {
            LowBatteryAlertRaised?.Invoke(this, alert);
        }

        return devices;
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        // Wait 8 seconds after app launch so boot/Bluetooth enumeration settles cleanly
        try { await Task.Delay(TimeSpan.FromSeconds(8), ct); }
        catch (OperationCanceledException) { return; }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RefreshNowAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Non-fatal: never crash background polling
            }

            int intervalSec = Math.Clamp(_configService.Current.Battery.PollIntervalSeconds, 15, 300);
            try { await Task.Delay(TimeSpan.FromSeconds(intervalSec), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private static async Task<IReadOnlyList<WirelessDeviceBatteryInfo>> PollAllDevicesAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            return Array.Empty<WirelessDeviceBatteryInfo>();

        var result = new List<WirelessDeviceBatteryInfo>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddUnique(WirelessDeviceBatteryInfo info)
        {
            string norm = info.Name.Trim();
            if (string.IsNullOrWhiteSpace(norm))
                return;

            if (seenNames.Add(norm))
            {
                result.Add(info);
            }
        }

        // 1. XInput controllers (Xbox / wireless XInput pads)
        try
        {
            foreach (var pad in QueryXInputControllers())
                AddUnique(pad);
        }
        catch { /* xinput1_4 unavailable */ }

        // 2. Windows PnP DEVPKEY_Device_BatteryLevel (Bluetooth / BLE / HID peripherals)
        try
        {
            foreach (var pnp in QuerySetupApiBatteryDevices())
                AddUnique(pnp);
        }
        catch { /* SetupAPI query failed */ }

        // 3. WinRT BLE GATT Battery Service (0x180F / 0x2A19) for BLE devices not exposed via PnP
        try
        {
            var gattDevices = await QueryBleGattBatteryDevicesAsync(ct);
            foreach (var gatt in gattDevices)
                AddUnique(gatt);
        }
        catch { /* BLE stack unavailable or no Bluetooth radio */ }

        return result;
    }

    public static WirelessDeviceKind InferDeviceKind(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return WirelessDeviceKind.Other;

        string n = name.ToLowerInvariant();
        if (n.Contains("xbox") || n.Contains("controller") || n.Contains("gamepad")
            || n.Contains("dualsense") || n.Contains("dualshock") || n.Contains("joy-con")
            || n.Contains("8bitdo") || n.Contains("pro controller"))
        {
            return WirelessDeviceKind.Controller;
        }

        if (n.Contains("mouse") || n.Contains("superlight") || n.Contains("deathadder")
            || n.Contains("viper") || n.Contains("basilisk") || n.Contains("aerox")
            || n.Contains("mx master") || n.Contains("mx anywhere") || n.Contains("g305")
            || n.Contains("g502") || n.Contains("g pro wireless"))
        {
            return WirelessDeviceKind.Mouse;
        }

        if (n.Contains("keyboard") || n.Contains("tastiera") || n.Contains("keychron")
            || n.Contains("blackwidow") || n.Contains("huntsman") || n.Contains("g915")
            || n.Contains("mx keys") || n.Contains("apex pro"))
        {
            return WirelessDeviceKind.Keyboard;
        }

        if (n.Contains("headset") || n.Contains("headphone") || n.Contains("cuffie")
            || n.Contains("airpods") || n.Contains("buds") || n.Contains("arctis")
            || n.Contains("cloud") || n.Contains("barracuda") || n.Contains("virtuoso")
            || n.Contains("hs80") || n.Contains("astro") || n.Contains("wh-1000")
            || n.Contains("audio") || n.Contains("earphone"))
        {
            return WirelessDeviceKind.Headset;
        }

        return WirelessDeviceKind.Other;
    }

    #region 1. XInput Native Battery Detection

    private const byte BatteryDevtypeGamepad = 0x00;
    private const byte BatteryTypeDisconnected = 0x00;
    private const byte BatteryTypeWired = 0x01;
    private const uint ErrorSuccess = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputBatteryInformation
    {
        public byte BatteryType;
        public byte BatteryLevel;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")]
    private static extern uint XInputGetBatteryInformation(
        uint dwUserIndex,
        byte devType,
        out XInputBatteryInformation pBatteryInformation);

    private static IEnumerable<WirelessDeviceBatteryInfo> QueryXInputControllers()
    {
        var list = new List<WirelessDeviceBatteryInfo>();
        for (uint slot = 0; slot < 4; slot++)
        {
            if (XInputGetBatteryInformation(slot, BatteryDevtypeGamepad, out var info) != ErrorSuccess)
                continue;

            if (info.BatteryType is BatteryTypeDisconnected or BatteryTypeWired)
                continue;

            int pct = info.BatteryLevel switch
            {
                0 => 5,   // BATTERY_LEVEL_EMPTY
                1 => 20,  // BATTERY_LEVEL_LOW
                2 => 60,  // BATTERY_LEVEL_MEDIUM
                3 => 100, // BATTERY_LEVEL_FULL
                _ => -1
            };

            if (pct < 0)
                continue;

            list.Add(new WirelessDeviceBatteryInfo(
                DeviceId: $"xinput:pad:{slot}",
                Name: $"Xbox Controller #{slot + 1}",
                Kind: WirelessDeviceKind.Controller,
                BatteryPercent: pct,
                IsCharging: false,
                Source: "XInput"));
        }

        return list;
    }

    #endregion

    #region 2. SetupAPI DEVPKEY_Device_BatteryLevel Native Detection

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfAllClasses = 0x00000004;
    private const uint DevPropTypeByte = 3;
    private const uint DevPropTypeUint32 = 7;

    // DEVPKEY_Device_BatteryLevel: {104EA319-6EE2-4701-BD47-8DDBF425BBE5}, pid 2
    private static readonly DevPropKey DevPkeyBatteryLevel = new()
    {
        FmtId = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
        Pid = 2
    };

    // DEVPKEY_Device_FriendlyName: {A45C254E-DF1C-4EFD-8020-67D146A850E0}, pid 14
    private static readonly DevPropKey DevPkeyFriendlyName = new()
    {
        FmtId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        Pid = 14
    };

    // DEVPKEY_Device_DeviceDesc: {A45C254E-DF1C-4EFD-8020-67D146A850E0}, pid 2
    private static readonly DevPropKey DevPkeyDeviceDesc = new()
    {
        FmtId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        Pid = 2
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey
    {
        public Guid FmtId;
        public uint Pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevInfoData
    {
        public uint CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevs(
        IntPtr classGuid,
        string? enumerator,
        IntPtr hwndParent,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(
        IntPtr deviceInfoSet,
        uint memberIndex,
        ref SpDevInfoData deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDevicePropertyW(
        IntPtr deviceInfoSet,
        ref SpDevInfoData deviceInfoData,
        ref DevPropKey propertyKey,
        out uint propertyType,
        byte[]? propertyBuffer,
        uint propertyBufferSize,
        out uint requiredSize,
        uint flags);

    private static IEnumerable<WirelessDeviceBatteryInfo> QuerySetupApiBatteryDevices()
    {
        var list = new List<WirelessDeviceBatteryInfo>();
        IntPtr devInfoSet = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        if (devInfoSet == IntPtr.Zero || devInfoSet == new IntPtr(-1))
            return list;

        try
        {
            var buf = new byte[512];
            var devData = new SpDevInfoData { CbSize = (uint)Marshal.SizeOf<SpDevInfoData>() };
            var batteryKey = DevPkeyBatteryLevel;

            for (uint index = 0; SetupDiEnumDeviceInfo(devInfoSet, index, ref devData); index++)
            {
                if (!SetupDiGetDevicePropertyW(devInfoSet, ref devData, ref batteryKey, out uint propType, buf, 4, out uint reqSize, 0))
                    continue;

                int batteryPct = -1;
                if (propType == DevPropTypeByte && reqSize >= 1)
                    batteryPct = buf[0];
                else if (propType == DevPropTypeUint32 && reqSize >= 4)
                    batteryPct = (int)BitConverter.ToUInt32(buf, 0);

                if (batteryPct < 0 || batteryPct > 100)
                    continue;

                string name = ReadSetupApiStringProperty(devInfoSet, ref devData, DevPkeyFriendlyName, buf)
                    ?? ReadSetupApiStringProperty(devInfoSet, ref devData, DevPkeyDeviceDesc, buf)
                    ?? $"Wireless Device #{index + 1}";

                // Strip generic Windows BT Hands-Free / Battery Service suffixes for cleaner display
                name = CleanDeviceName(name);
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                list.Add(new WirelessDeviceBatteryInfo(
                    DeviceId: $"pnp:{name.ToLowerInvariant()}",
                    Name: name,
                    Kind: InferDeviceKind(name),
                    BatteryPercent: batteryPct,
                    IsCharging: false,
                    Source: "Bluetooth/PnP"));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfoSet);
        }

        return list;
    }

    private static string? ReadSetupApiStringProperty(IntPtr set, ref SpDevInfoData data, DevPropKey key, byte[] buf)
    {
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out _, buf, (uint)buf.Length, out uint reqSize, 0) || reqSize < 2)
            return null;

        int bytes = (int)Math.Min(reqSize, (uint)buf.Length);
        return Encoding.Unicode.GetString(buf, 0, bytes).TrimEnd('\0').Trim();
    }

    private static string CleanDeviceName(string raw)
    {
        string s = raw.Trim();
        string[] suffixes = [" Hands-Free AG Audio", " Hands-Free", " Stereo", " Avrcp Transport", " Battery Service"];
        foreach (var suffix in suffixes)
        {
            if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                s = s[..^suffix.Length].Trim();
        }
        return s;
    }

    #endregion

    #region 3. WinRT BLE GATT Battery Service (0x180F / 0x2A19)

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task<IReadOnlyList<WirelessDeviceBatteryInfo>> QueryBleGattBatteryDevicesAsync(CancellationToken ct)
    {
        var list = new List<WirelessDeviceBatteryInfo>();
        string selector = Windows.Devices.Bluetooth.GenericAttributeProfile.GattDeviceService
            .GetDeviceSelectorFromUuid(Windows.Devices.Bluetooth.GenericAttributeProfile.GattServiceUuids.Battery);

        var services = await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(selector);
        if (services is null || services.Count == 0)
            return list;

        foreach (var devInfo in services)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var gattService = await Windows.Devices.Bluetooth.GenericAttributeProfile.GattDeviceService.FromIdAsync(devInfo.Id);
                if (gattService is null)
                    continue;

                var charsResult = await gattService.GetCharacteristicsForUuidAsync(
                    Windows.Devices.Bluetooth.GenericAttributeProfile.GattCharacteristicUuids.BatteryLevel,
                    Windows.Devices.Bluetooth.BluetoothCacheMode.Cached);

                if (charsResult.Status != Windows.Devices.Bluetooth.GenericAttributeProfile.GattCommunicationStatus.Success
                    || charsResult.Characteristics.Count == 0)
                {
                    continue;
                }

                var readResult = await charsResult.Characteristics[0].ReadValueAsync(
                    Windows.Devices.Bluetooth.BluetoothCacheMode.Cached);
                if (readResult.Status != Windows.Devices.Bluetooth.GenericAttributeProfile.GattCommunicationStatus.Success
                    || readResult.Value is null
                    || readResult.Value.Length == 0)
                {
                    continue;
                }

                var reader = Windows.Storage.Streams.DataReader.FromBuffer(readResult.Value);
                int pct = reader.ReadByte();
                if (pct > 100)
                    continue;

                string name = CleanDeviceName(gattService.Device?.Name ?? devInfo.Name);
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                list.Add(new WirelessDeviceBatteryInfo(
                    DeviceId: $"ble:{name.ToLowerInvariant()}",
                    Name: name,
                    Kind: InferDeviceKind(name),
                    BatteryPercent: pct,
                    IsCharging: false,
                    Source: "BLE GATT"));
            }
            catch
            {
                // Individual BLE peripheral sleeping or out of range
            }
        }

        return list;
    }

    #endregion

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
