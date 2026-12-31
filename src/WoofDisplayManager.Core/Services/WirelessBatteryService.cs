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

    public string BatteryBadge => BatteryPercent < 0
        ? "—"
        : (IsCharging ? $"{BatteryPercent}% ⚡" : $"{BatteryPercent}%");
}

/// <summary>
/// Resolved visual style for the non-intrusive Wireless Smart Notification popup, synchronized with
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
    string PrimaryFontFamily = "Segoe UI",
    double BorderThickness = 1.8,
    bool UseHardShadow = false,
    bool UsePixelCrispEdges = false,
    string HeaderPrefix = "")
{
    public static BatteryAlertPopupStyle Resolve(
        LcdThemeStyle themeStyle,
        string? displayAccentHex,
        string? argbColorHex = null)
    {
        var tokens = WoofDisplayManager.Core.Rendering.Themes.WoofThemeRegistry.Resolve(themeStyle, displayAccentHex);
        var desc = tokens.ToDescriptor();
        string secondaryHex = !string.IsNullOrWhiteSpace(argbColorHex) && SKColor.TryParse(argbColorHex.Trim(), out var ledCol)
            ? LcdThemeDescriptor.ToHex(ledCol)
            : desc.SecondaryAccentHex;

        // Clean & Cyberpunk remain strictly unchanged; the 5 redesigned themes carry distinctive frame styling.
        string borderHex = desc.Style switch
        {
            LcdThemeStyle.AncientRome => "#D4AF37",
            LcdThemeStyle.Western => "#8C5828",
            LcdThemeStyle.ComicBook => "#0B0B10",
            LcdThemeStyle.Pompompurin => "#F4A4B8",
            LcdThemeStyle.Retro8Bit => desc.PrimaryAccentHex,
            _ => desc.PrimaryAccentHex
        };

        double cornerRadius = desc.Style switch
        {
            LcdThemeStyle.AncientRome => 2.0,
            LcdThemeStyle.Western => 3.0,
            LcdThemeStyle.ComicBook => 2.0,
            LcdThemeStyle.Pompompurin => 18.0,
            LcdThemeStyle.Retro8Bit => 0.0,
            _ => Math.Clamp(desc.CornerRadius, 2.0, 14.0)
        };

        double borderThickness = desc.Style switch
        {
            LcdThemeStyle.AncientRome => 2.2,
            LcdThemeStyle.Western => 2.4,
            LcdThemeStyle.ComicBook => 3.2,
            LcdThemeStyle.Pompompurin => 2.4,
            LcdThemeStyle.Retro8Bit => 3.0,
            _ => 1.8
        };

        string headerPrefix = desc.Style switch
        {
            LcdThemeStyle.AncientRome => "❖ ",
            LcdThemeStyle.Western => "★ ",
            LcdThemeStyle.ComicBook => "⚡ ",
            LcdThemeStyle.Pompompurin => "✦ ",
            LcdThemeStyle.Retro8Bit => "► ",
            _ => string.Empty
        };

        return new BatteryAlertPopupStyle(
            ThemeStyle: desc.Style,
            BackgroundHex: desc.BackgroundHex,
            CardBackgroundHex: desc.CardBackgroundHex,
            BorderHex: borderHex,
            PrimaryAccentHex: desc.PrimaryAccentHex,
            SecondaryAccentHex: secondaryHex,
            TextPrimaryHex: desc.TextPrimaryHex,
            TextMutedHex: desc.TextMutedHex,
            TrackHex: desc.TrackColorHex,
            BadgeForegroundHex: desc.BadgeForegroundHex,
            CornerRadius: cornerRadius,
            UseMonospace: desc.UseMonospace,
            PrimaryFontFamily: tokens.Typography.PrimaryFontFamily,
            BorderThickness: borderThickness,
            UseHardShadow: desc.Style == LcdThemeStyle.ComicBook,
            UsePixelCrispEdges: desc.Style == LcdThemeStyle.Retro8Bit,
            HeaderPrefix: headerPrefix);
    }
}

/// <summary>
/// Pure, deterministic threshold &amp; per-device cooldown tracker (legacy compatibility + low-battery helper).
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
        int rearmLevel = Math.Min(100, threshold + 5);
        var alerts = new List<WirelessDeviceBatteryInfo>();

        foreach (var dev in devices)
        {
            if (dev.BatteryPercent < 0 || dev.BatteryPercent > 100)
                continue;

            if (dev.IsCharging || dev.BatteryPercent > rearmLevel)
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
/// Unified, non-invasive Windows wireless device &amp; battery service (single source of truth for
/// Home, "Dispositivi wireless", and WOOF Wireless Smart Notifications):
///   1. Event-driven refresh hooks (WM_DEVICECHANGE + WinRT Bluetooth/BLE DeviceWatcher)
///   2. Lightweight periodic battery polling (45–60s) + on-demand manual refresh
///   3. Native Windows providers: XInput, SetupAPI PnP (DEVPKEY_Device_BatteryLevel + ContainerId + Manufacturer),
///      and WinRT BLE GATT Battery Service (0x180F / 0x2A19 + optional 0x2A1A Battery Power State)
///   4. Deterministic deduplication &amp; persistent WOOF-internal device aliases (never modifies Windows registry)
/// </summary>
public sealed class WirelessBatteryService : IDisposable
{
    private readonly ConfigService _configService;
    private readonly BatteryAlertTracker _tracker = new();
    private readonly UsbHidWirelessBatteryProvider _usbHidProvider;
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private Timer? _deviceChangeDebounceTimer;
    private object? _bleWatcher;
    private bool _disposed;

    private IReadOnlyList<WirelessDeviceRawObservation> _lastRawObservations = Array.Empty<WirelessDeviceRawObservation>();
    private IReadOnlyList<WirelessDeviceState> _currentDeviceStates = Array.Empty<WirelessDeviceState>();
    private IReadOnlyList<WirelessDeviceBatteryInfo> _currentDevices = Array.Empty<WirelessDeviceBatteryInfo>();

    public IReadOnlyList<WirelessDeviceState> CurrentDeviceStates
    {
        get
        {
            lock (_stateLock) return _currentDeviceStates;
        }
    }

    public IReadOnlyList<WirelessDeviceBatteryInfo> CurrentDevices
    {
        get
        {
            lock (_stateLock) return _currentDevices;
        }
    }

    public event EventHandler<IReadOnlyList<WirelessDeviceState>>? DeviceStatesUpdated;
    public event EventHandler<IReadOnlyList<WirelessDeviceBatteryInfo>>? DevicesUpdated;
    public event EventHandler<WirelessDeviceBatteryInfo>? LowBatteryAlertRaised;

    public WirelessBatteryService(ConfigService configService)
    {
        _configService = configService;
        _usbHidProvider = new UsbHidWirelessBatteryProvider(NotifyHardwareDeviceChanged);
    }

    public void Start()
    {
        if (_pollTask is not null)
            return;

        _cts = new CancellationTokenSource();
        StartDeviceWatcherIfSupported();
        _pollTask = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    public async Task StopAsync()
    {
        StopDeviceWatcher();
        _usbHidProvider.StopListeners();
        _deviceChangeDebounceTimer?.Dispose();
        _deviceChangeDebounceTimer = null;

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

    /// <summary>
    /// Called by MainWindow WndProc on WM_DEVICECHANGE (DBT_DEVNODES_CHANGED / arrival / removal)
    /// and by internal Bluetooth DeviceWatcher to refresh connected devices with a 1.5s debounce.
    /// </summary>
    public void NotifyHardwareDeviceChanged()
    {
        if (_disposed || _cts is null || _cts.IsCancellationRequested)
            return;

        lock (_stateLock)
        {
            if (_deviceChangeDebounceTimer is null)
            {
                _deviceChangeDebounceTimer = new Timer(
                    _ => _ = RefreshNowAsync(_cts?.Token ?? CancellationToken.None),
                    null,
                    TimeSpan.FromMilliseconds(1500),
                    Timeout.InfiniteTimeSpan);
            }
            else
            {
                _deviceChangeDebounceTimer.Change(TimeSpan.FromMilliseconds(1500), Timeout.InfiniteTimeSpan);
            }
        }
    }

    public void SetDeviceAlias(string stableDeviceId, string? customAlias)
    {
        if (string.IsNullOrWhiteSpace(stableDeviceId))
            return;

        _configService.Update(c => WirelessDeviceCatalog.SetAlias(c.Battery, stableDeviceId, customAlias));
        ReprojectFromCachedObservations();
    }

    public void ResetDeviceAlias(string stableDeviceId)
    {
        if (string.IsNullOrWhiteSpace(stableDeviceId))
            return;

        _configService.Update(c => WirelessDeviceCatalog.ResetAlias(c.Battery, stableDeviceId));
        ReprojectFromCachedObservations();
    }

    public void NotifyConfigChanged()
    {
        ReprojectFromCachedObservations();
    }

    private void ReprojectFromCachedObservations()
    {
        IReadOnlyList<WirelessDeviceRawObservation> cached;
        lock (_stateLock)
        {
            cached = _lastRawObservations;
        }

        var states = WirelessDeviceCatalog.BuildCatalog(cached, _configService.Current.Battery, DateTime.UtcNow);
        var legacy = states.Select(s => s.ToLegacyBatteryInfo()).ToList();

        lock (_stateLock)
        {
            _currentDeviceStates = states;
            _currentDevices = legacy;
        }

        DeviceStatesUpdated?.Invoke(this, states);
        DevicesUpdated?.Invoke(this, legacy);
    }

    public async Task<IReadOnlyList<WirelessDeviceState>> RefreshStatesNowAsync(CancellationToken ct = default)
    {
        if (!await _refreshGate.WaitAsync(0, ct).ConfigureAwait(false))
            return CurrentDeviceStates;

        try
        {
            var raw = await PollAllRawObservationsAsync(ct).ConfigureAwait(false);
            var states = WirelessDeviceCatalog.BuildCatalog(raw, _configService.Current.Battery, DateTime.UtcNow);
            var legacy = states.Select(s => s.ToLegacyBatteryInfo()).ToList();

            lock (_stateLock)
            {
                _lastRawObservations = raw;
                _currentDeviceStates = states;
                _currentDevices = legacy;
            }

            DeviceStatesUpdated?.Invoke(this, states);
            DevicesUpdated?.Invoke(this, legacy);

            // Legacy event kept active only when smart notification service isn't taking over
            if (LowBatteryAlertRaised is not null)
            {
                var cfg = _configService.Current.Battery;
                var alerts = _tracker.Evaluate(
                    legacy,
                    cfg.Enabled && cfg.LowBatteryAlertEnabled,
                    cfg.LowBatteryThresholdPercent,
                    TimeSpan.FromMinutes(Math.Clamp(cfg.AlertCooldownMinutes, 1, 120)),
                    DateTime.UtcNow);

                foreach (var alert in alerts)
                    LowBatteryAlertRaised.Invoke(this, alert);
            }

            return states;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public async Task<IReadOnlyList<WirelessDeviceBatteryInfo>> RefreshNowAsync(CancellationToken ct = default)
    {
        var states = await RefreshStatesNowAsync(ct).ConfigureAwait(false);
        return states.Select(s => s.ToLegacyBatteryInfo()).ToList();
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        // Short initial settle delay so Windows PnP / Bluetooth services finish startup cleanly
        try { await Task.Delay(TimeSpan.FromSeconds(4), ct); }
        catch (OperationCanceledException) { return; }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RefreshStatesNowAsync(ct).ConfigureAwait(false);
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

    private void StartDeviceWatcherIfSupported()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            return;

        try
        {
            StartBleDeviceWatcherWindows();
        }
        catch
        {
            // Non-fatal if Bluetooth stack is absent
        }
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private void StartBleDeviceWatcherWindows()
    {
        string selector = Windows.Devices.Bluetooth.GenericAttributeProfile.GattDeviceService
            .GetDeviceSelectorFromUuid(Windows.Devices.Bluetooth.GenericAttributeProfile.GattServiceUuids.Battery);
        var watcher = Windows.Devices.Enumeration.DeviceInformation.CreateWatcher(selector);
        watcher.Added += (_, _) => NotifyHardwareDeviceChanged();
        watcher.Removed += (_, _) => NotifyHardwareDeviceChanged();
        watcher.Updated += (_, _) => NotifyHardwareDeviceChanged();
        watcher.Start();
        _bleWatcher = watcher;
    }

    private void StopDeviceWatcher()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            return;

        try
        {
            if (_bleWatcher is Windows.Devices.Enumeration.DeviceWatcher watcher)
            {
                if (watcher.Status is Windows.Devices.Enumeration.DeviceWatcherStatus.Started
                    or Windows.Devices.Enumeration.DeviceWatcherStatus.EnumerationCompleted)
                {
                    watcher.Stop();
                }
            }
        }
        catch { /* ignore */ }
        _bleWatcher = null;
    }

    private async Task<IReadOnlyList<WirelessDeviceRawObservation>> PollAllRawObservationsAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            return Array.Empty<WirelessDeviceRawObservation>();

        var observations = new List<WirelessDeviceRawObservation>();
        var claimedControllerVids = new HashSet<ushort>();

        // 1. Native Win32 USB-HID 2.4 GHz receivers (Xenta / Attack Shark, Royuan / Epomaker, GameSir)
        int claimedGameSirPads = 0;
        try
        {
            var hidObs = await _usbHidProvider.PollAsync(ct).ConfigureAwait(false);
            observations.AddRange(hidObs);

            foreach (var obs in hidObs)
            {
                if (obs.Kind == WirelessDeviceKind.Controller
                    && obs.IsConnected
                    && !string.IsNullOrWhiteSpace(obs.HardwareId)
                    && UsbHidWirelessBatteryProvider.TryParseVidPidFromHidPath(obs.HardwareId, out ushort hidVid, out _))
                {
                    claimedControllerVids.Add(hidVid);
                    if (hidVid == GameSirHidBatteryProtocol.VendorId)
                        claimedGameSirPads++;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch { /* USB-HID provider non-fatal */ }

        // 2. XInput controllers (Xbox / wireless XInput pads; suppresses duplicate generic wired entries
        //    when a vendor USB-HID controller like GameSir has already reported live battery telemetry)
        try
        {
            observations.AddRange(QueryXInputControllers(claimedControllerVids, claimedGameSirPads));
        }
        catch { /* xinput1_4 unavailable */ }

        // 3. Windows PnP DEVPKEY_Device_BatteryLevel + ContainerId + Manufacturer (Bluetooth / BLE / HID)
        try
        {
            observations.AddRange(QuerySetupApiBatteryDevices());
        }
        catch { /* SetupAPI query failed */ }

        // 4. WinRT BLE GATT Battery Service (0x180F / 0x2A19 + optional 0x2A1A Battery Power State)
        try
        {
            var gatt = await QueryBleGattBatteryDevicesAsync(ct).ConfigureAwait(false);
            observations.AddRange(gatt);
        }
        catch { /* BLE stack unavailable or no Bluetooth radio */ }

        return observations;
    }

    /// <summary>
    /// Determines whether a wired XInput slot is a duplicate of a controller already reported
    /// with live battery telemetry over vendor USB-HID (either exact VID match or a GameSir
    /// dongle spoofing the standard wired Xbox 360 PID 045E:028E).
    /// </summary>
    public static bool ShouldSuppressXInputSlot(
        bool isWiredXInput,
        bool hasVidPid,
        ushort vid,
        ushort pid,
        IReadOnlySet<ushort> claimedControllerVids,
        ref int remainingSpoofedGameSirSlots)
    {
        if (hasVidPid && claimedControllerVids.Contains(vid))
        {
            if (vid == GameSirHidBatteryProtocol.VendorId && remainingSpoofedGameSirSlots > 0)
                remainingSpoofedGameSirSlots--;
            return true;
        }

        if (isWiredXInput
            && remainingSpoofedGameSirSlots > 0
            && (!hasVidPid || (vid == 0x045E && pid == 0x028E)))
        {
            remainingSpoofedGameSirSlots--;
            return true;
        }

        return false;
    }

    public static WirelessDeviceKind InferDeviceKind(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return WirelessDeviceKind.Other;

        string n = name.ToLowerInvariant();
        if (n.Contains("xbox") || n.Contains("controller") || n.Contains("gamepad")
            || n.Contains("dualsense") || n.Contains("dualshock") || n.Contains("joy-con")
            || n.Contains("8bitdo") || n.Contains("pro controller") || n.Contains("gamesir"))
        {
            return WirelessDeviceKind.Controller;
        }

        if (n.Contains("mouse") || n.Contains("superlight") || n.Contains("deathadder")
            || n.Contains("viper") || n.Contains("basilisk") || n.Contains("aerox")
            || n.Contains("mx master") || n.Contains("mx anywhere") || n.Contains("g305")
            || n.Contains("g502") || n.Contains("g pro wireless")
            || n.Contains("attack shark") || n.Contains("attackshark") || n.Contains("xenta")
            || n.Contains("furycube") || n.Contains("delux") || n.Contains("inphic")
            || n.Contains("mambasnake"))
        {
            return WirelessDeviceKind.Mouse;
        }

        if (n.Contains("keyboard") || n.Contains("tastiera") || n.Contains("keychron")
            || n.Contains("blackwidow") || n.Contains("huntsman") || n.Contains("g915")
            || n.Contains("mx keys") || n.Contains("apex pro")
            || n.Contains("epomaker") || n.Contains("th80") || n.Contains("royuan")
            || n.Contains("rongyuan") || n.Contains("akko"))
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

    /// <summary>
    /// Decodes the official Bluetooth SIG GATT Battery Power State characteristic (UUID 0x2A1A, 1-byte bitfield).
    /// Bits 4..5 encode charging state: 0=Unknown, 1=NotChargeable, 2=NotCharging, 3=Charging.
    /// Bits 2..3 encode discharging state: 2=NotDischarging, 3=Discharging.
    /// Never invents a Charging state when bits are 0 (Unknown).
    /// </summary>
    public static WirelessChargingState DecodeBleBatteryPowerState(byte powerStateByte, int? batteryPercent)
    {
        int dischargingBits = (powerStateByte >> 2) & 0x03;
        int chargingBits = (powerStateByte >> 4) & 0x03;

        if (chargingBits == 3)
        {
            return batteryPercent == 100
                ? WirelessChargingState.FullyCharged
                : WirelessChargingState.Charging;
        }

        if (chargingBits == 2 && dischargingBits == 2)
        {
            return batteryPercent == 100
                ? WirelessChargingState.FullyCharged
                : WirelessChargingState.PluggedNotCharging;
        }

        if (dischargingBits == 3)
            return WirelessChargingState.Discharging;

        return WirelessChargingState.Unknown;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLX;
        public short ThumbLY;
        public short ThumbRX;
        public short ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputVibration
    {
        public ushort LeftMotorSpeed;
        public ushort RightMotorSpeed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputCapabilitiesEx
    {
        public byte Type;
        public byte SubType;
        public ushort Flags;
        public XInputGamepad Gamepad;
        public XInputVibration Vibration;
        public ushort VendorId;
        public ushort ProductId;
        public ushort Revision;
        public ushort Unknown1;
        public uint Unknown2;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")]
    private static extern uint XInputGetBatteryInformation(
        uint dwUserIndex,
        byte devType,
        out XInputBatteryInformation pBatteryInformation);

    [DllImport("xinput1_4.dll", EntryPoint = "#108")]
    private static extern uint XInputGetCapabilitiesEx(
        uint dwReserved,
        uint dwUserIndex,
        uint dwFlags,
        out XInputCapabilitiesEx pCapabilities);

    private static bool TryGetXInputVidPid(uint slot, out ushort vid, out ushort pid)
    {
        try
        {
            if (XInputGetCapabilitiesEx(1, slot, 0, out var caps) == ErrorSuccess
                && caps.VendorId != 0
                && caps.ProductId != 0)
            {
                vid = caps.VendorId;
                pid = caps.ProductId;
                return true;
            }
        }
        catch
        {
            // Entry point #108 unavailable on stripped/older runtime
        }

        vid = 0;
        pid = 0;
        return false;
    }

    private static IEnumerable<WirelessDeviceRawObservation> QueryXInputControllers(
        IReadOnlySet<ushort> claimedControllerVids,
        int claimedGameSirPads)
    {
        var list = new List<WirelessDeviceRawObservation>();
        int remainingSpoofedGameSir = claimedGameSirPads;

        for (uint slot = 0; slot < 4; slot++)
        {
            if (XInputGetBatteryInformation(slot, BatteryDevtypeGamepad, out var info) != ErrorSuccess)
                continue;

            if (info.BatteryType == BatteryTypeDisconnected)
                continue;

            bool isWired = info.BatteryType == BatteryTypeWired;
            bool hasVidPid = TryGetXInputVidPid(slot, out ushort vid, out ushort pid);

            if (ShouldSuppressXInputSlot(
                isWired,
                hasVidPid,
                vid,
                pid,
                claimedControllerVids,
                ref remainingSpoofedGameSir))
            {
                continue;
            }

            string? hardwareId = hasVidPid ? $@"USB\VID_{vid:X4}&PID_{pid:X4}" : null;

            if (isWired)
            {
                if (hasVidPid && vid == GameSirHidBatteryProtocol.VendorId)
                {
                    var gsModel = GameSirHidBatteryProtocol.GetModel(pid);
                    string gsName = gsModel?.DefaultName ?? "GameSir Controller";
                    string gsSlot = gsModel?.StableSlotKey ?? $"xinput:{vid:x4}:{pid:x4}";

                    list.Add(new WirelessDeviceRawObservation(
                        RawDeviceId: gsSlot,
                        OriginalName: gsName,
                        Kind: WirelessDeviceKind.Controller,
                        ConnectionType: WirelessConnectionType.XInput,
                        IsConnected: true,
                        BatteryPercent: null,
                        ChargingState: WirelessChargingState.Unknown,
                        Source: "XInput",
                        HardwareId: hardwareId,
                        SerialOrMac: gsSlot,
                        Manufacturer: "GameSir",
                        Model: $"{gsName} ({vid:X4}:{pid:X4})",
                        DiagnosticNotes: $"Controller GameSir rilevato via XInput ({vid:X4}:{pid:X4}) — batteria non esposta su interfaccia HID/XInput"));
                    continue;
                }

                // Wired XInput does not reliably expose whether a battery pack is charging or absent -> Unknown
                string wiredDiag = hasVidPid
                    ? $"XInput Wired ({vid:X4}:{pid:X4} — stato batteria/ricarica non esposto da XInput)"
                    : "XInput Wired (stato ricarica non esposto da XInput)";

                list.Add(new WirelessDeviceRawObservation(
                    RawDeviceId: $"xinput:pad:{slot}",
                    OriginalName: $"Xbox Controller #{slot + 1}",
                    Kind: WirelessDeviceKind.Controller,
                    ConnectionType: WirelessConnectionType.XInput,
                    IsConnected: true,
                    BatteryPercent: null,
                    ChargingState: WirelessChargingState.Unknown,
                    Source: "XInput",
                    HardwareId: hardwareId,
                    Manufacturer: hasVidPid && vid != 0x045E ? null : "Microsoft",
                    DiagnosticNotes: wiredDiag));
                continue;
            }

            int? pct = info.BatteryLevel switch
            {
                0 => 5,   // BATTERY_LEVEL_EMPTY
                1 => 20,  // BATTERY_LEVEL_LOW
                2 => 60,  // BATTERY_LEVEL_MEDIUM
                3 => 100, // BATTERY_LEVEL_FULL
                _ => null
            };

            list.Add(new WirelessDeviceRawObservation(
                RawDeviceId: $"xinput:pad:{slot}",
                OriginalName: $"Xbox Controller #{slot + 1}",
                Kind: WirelessDeviceKind.Controller,
                ConnectionType: WirelessConnectionType.XInput,
                IsConnected: true,
                BatteryPercent: pct,
                ChargingState: WirelessChargingState.Discharging,
                Source: "XInput",
                HardwareId: hardwareId,
                Manufacturer: "Microsoft",
                DiagnosticNotes: $"XInput Wireless (step level={info.BatteryLevel})"));
        }

        return list;
    }

    #endregion

    #region 2. SetupAPI DEVPKEY_Device_BatteryLevel + ContainerId + Metadata

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfAllClasses = 0x00000004;
    private const uint DevPropTypeByte = 3;
    private const uint DevPropTypeUint32 = 7;
    private const uint DevPropTypeGuid = 13;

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

    // DEVPKEY_Device_Manufacturer: {A45C254E-DF1C-4EFD-8020-67D146A850E0}, pid 13
    private static readonly DevPropKey DevPkeyManufacturer = new()
    {
        FmtId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        Pid = 13
    };

    // DEVPKEY_Device_HardwareIds: {A45C254E-DF1C-4EFD-8020-67D146A850E0}, pid 3
    private static readonly DevPropKey DevPkeyHardwareIds = new()
    {
        FmtId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        Pid = 3
    };

    // DEVPKEY_Device_ContainerId: {8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C}, pid 2
    private static readonly DevPropKey DevPkeyContainerId = new()
    {
        FmtId = new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"),
        Pid = 2
    };

    // DEVPKEY_Device_InstanceId: {78C34FC8-104A-4ACA-9EA4-524D52996E57}, pid 256
    private static readonly DevPropKey DevPkeyInstanceId = new()
    {
        FmtId = new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"),
        Pid = 256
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

    private static IEnumerable<WirelessDeviceRawObservation> QuerySetupApiBatteryDevices()
    {
        var list = new List<WirelessDeviceRawObservation>();
        IntPtr devInfoSet = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, DigcfPresent | DigcfAllClasses);
        if (devInfoSet == IntPtr.Zero || devInfoSet == new IntPtr(-1))
            return list;

        try
        {
            var buf = new byte[1024];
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

                string? manufacturer = ReadSetupApiStringProperty(devInfoSet, ref devData, DevPkeyManufacturer, buf);
                string? hardwareId = ReadSetupApiStringProperty(devInfoSet, ref devData, DevPkeyHardwareIds, buf);
                string? instanceId = ReadSetupApiStringProperty(devInfoSet, ref devData, DevPkeyInstanceId, buf);
                string? containerId = ReadSetupApiGuidProperty(devInfoSet, ref devData, DevPkeyContainerId, buf);

                var connType = InferConnectionTypeFromIds(instanceId, hardwareId);

                list.Add(new WirelessDeviceRawObservation(
                    RawDeviceId: !string.IsNullOrWhiteSpace(instanceId) ? $"pnp:{instanceId}" : $"pnp:{name.ToLowerInvariant()}",
                    OriginalName: name,
                    Kind: InferDeviceKind(name),
                    ConnectionType: connType,
                    IsConnected: true,
                    BatteryPercent: batteryPct,
                    ChargingState: WirelessChargingState.Unknown, // SetupAPI DEVPKEY_Device_BatteryLevel does not carry charging state
                    Source: "Bluetooth/PnP",
                    ContainerId: containerId,
                    HardwareId: hardwareId,
                    Manufacturer: manufacturer,
                    DiagnosticNotes: "PnP DEVPKEY_Device_BatteryLevel"));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfoSet);
        }

        return list;
    }

    private static WirelessConnectionType InferConnectionTypeFromIds(string? instanceId, string? hardwareId)
    {
        string combined = $"{instanceId} {hardwareId}".ToUpperInvariant();
        if (combined.Contains("BTHLE"))
            return WirelessConnectionType.Ble;
        if (combined.Contains("BTHENUM") || combined.Contains("BTH"))
            return WirelessConnectionType.Bluetooth;
        if (combined.Contains("HID") || combined.Contains("USB"))
            return WirelessConnectionType.UsbHid;
        return WirelessConnectionType.Unknown;
    }

    private static string? ReadSetupApiStringProperty(IntPtr set, ref SpDevInfoData data, DevPropKey key, byte[] buf)
    {
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out _, buf, (uint)buf.Length, out uint reqSize, 0) || reqSize < 2)
            return null;

        int bytes = (int)Math.Min(reqSize, (uint)buf.Length);
        string raw = Encoding.Unicode.GetString(buf, 0, bytes);
        int firstNull = raw.IndexOf('\0');
        return (firstNull >= 0 ? raw[..firstNull] : raw).Trim();
    }

    private static string? ReadSetupApiGuidProperty(IntPtr set, ref SpDevInfoData data, DevPropKey key, byte[] buf)
    {
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out uint propType, buf, 16, out uint reqSize, 0)
            || propType != DevPropTypeGuid
            || reqSize < 16)
        {
            return null;
        }

        var guid = new Guid(buf.AsSpan(0, 16));
        return guid == Guid.Empty ? null : guid.ToString("D");
    }

    #endregion

    #region 3. WinRT BLE GATT Battery Service (0x180F / 0x2A19 + Optional 0x2A1A Power State)

    private static readonly Guid GattBatteryPowerStateUuid = new("00002A1A-0000-1000-8000-00805F9B34FB");

    [SupportedOSPlatform("windows10.0.19041.0")]
    private static async Task<IReadOnlyList<WirelessDeviceRawObservation>> QueryBleGattBatteryDevicesAsync(CancellationToken ct)
    {
        var list = new List<WirelessDeviceRawObservation>();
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

                int? pct = null;
                var charsResult = await gattService.GetCharacteristicsForUuidAsync(
                    Windows.Devices.Bluetooth.GenericAttributeProfile.GattCharacteristicUuids.BatteryLevel,
                    Windows.Devices.Bluetooth.BluetoothCacheMode.Cached);

                if (charsResult.Status == Windows.Devices.Bluetooth.GenericAttributeProfile.GattCommunicationStatus.Success
                    && charsResult.Characteristics.Count > 0)
                {
                    var readResult = await charsResult.Characteristics[0].ReadValueAsync(
                        Windows.Devices.Bluetooth.BluetoothCacheMode.Cached);
                    if (readResult.Status == Windows.Devices.Bluetooth.GenericAttributeProfile.GattCommunicationStatus.Success
                        && readResult.Value is not null
                        && readResult.Value.Length > 0)
                    {
                        var reader = Windows.Storage.Streams.DataReader.FromBuffer(readResult.Value);
                        byte rawPct = reader.ReadByte();
                        if (rawPct <= 100)
                            pct = rawPct;
                    }
                }

                // Optionally read GATT Battery Power State (0x2A1A) if the peripheral genuinely exposes it
                var chargingState = WirelessChargingState.Unknown;
                try
                {
                    var pwrResult = await gattService.GetCharacteristicsForUuidAsync(
                        GattBatteryPowerStateUuid,
                        Windows.Devices.Bluetooth.BluetoothCacheMode.Cached);
                    if (pwrResult.Status == Windows.Devices.Bluetooth.GenericAttributeProfile.GattCommunicationStatus.Success
                        && pwrResult.Characteristics.Count > 0)
                    {
                        var readPwr = await pwrResult.Characteristics[0].ReadValueAsync(
                            Windows.Devices.Bluetooth.BluetoothCacheMode.Cached);
                        if (readPwr.Status == Windows.Devices.Bluetooth.GenericAttributeProfile.GattCommunicationStatus.Success
                            && readPwr.Value is not null
                            && readPwr.Value.Length > 0)
                        {
                            var pwrReader = Windows.Storage.Streams.DataReader.FromBuffer(readPwr.Value);
                            chargingState = DecodeBleBatteryPowerState(pwrReader.ReadByte(), pct);
                        }
                    }
                }
                catch { /* Peripheral does not expose optional 0x2A1A characteristic */ }

                string name = gattService.Device?.Name ?? devInfo.Name;
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                string? btAddr = gattService.Device is not null && gattService.Device.BluetoothAddress != 0
                    ? gattService.Device.BluetoothAddress.ToString("X12")
                    : null;

                string? containerId = devInfo.Properties.TryGetValue("System.Devices.ContainerId", out var cidObj) && cidObj is Guid cidGuid && cidGuid != Guid.Empty
                    ? cidGuid.ToString("D")
                    : null;

                bool connected = gattService.Device?.ConnectionStatus == Windows.Devices.Bluetooth.BluetoothConnectionStatus.Connected;

                list.Add(new WirelessDeviceRawObservation(
                    RawDeviceId: btAddr is not null ? $"ble:{btAddr}" : $"ble:{name.ToLowerInvariant()}",
                    OriginalName: name,
                    Kind: InferDeviceKind(name),
                    ConnectionType: WirelessConnectionType.Ble,
                    IsConnected: connected,
                    BatteryPercent: pct,
                    ChargingState: chargingState,
                    Source: "BLE GATT",
                    ContainerId: containerId,
                    SerialOrMac: btAddr,
                    DiagnosticNotes: chargingState == WirelessChargingState.Unknown
                        ? "BLE GATT 0x180F"
                        : $"BLE GATT 0x180F + 0x2A1A ({chargingState})"));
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
        StopDeviceWatcher();
        _usbHidProvider.Dispose();
        _deviceChangeDebounceTimer?.Dispose();
        _deviceChangeDebounceTimer = null;
        _cts?.Cancel();
        _cts?.Dispose();
        _refreshGate.Dispose();
    }
}
