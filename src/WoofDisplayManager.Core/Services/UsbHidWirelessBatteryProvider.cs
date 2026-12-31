using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Parsed single 5-byte battery frame from a Xenta 2.4 GHz mouse receiver (VID 0x1D57, e.g. PID 0xFA60 / 0xFA65).
/// </summary>
public sealed record XentaFrameParseResult(
    byte ModelCode,
    string? ModelName,
    string? BrandName,
    bool IsKnownModel,
    bool IsOnExternalPower,
    int? BatteryPercent);

/// <summary>
/// Parsed 64-byte status reply from a Royuan / Rongyuan 2.4 GHz receiver (e.g. VID 0x3151 PID 0x4011 Epomaker TH80 SE)
/// in response to the read-only 0xF7 status feature report.
/// </summary>
public sealed record RongyuanStatusReply(
    bool RelayedReplyWaiting,
    int? KeyboardBatteryPercent,
    int? MouseBatteryPercent,
    bool KeyboardOnline,
    bool MouseOnline,
    bool ReceiverReadyToRelay,
    byte DeviceMask);

/// <summary>
/// Pure, deterministic state tracker for one Xenta passive HID collection.
/// Enforces the hardware-verified rule that two consecutive battery frames must agree before confirming
/// a reading (filtering the spurious "100% on battery" wake-up frame emitted on radio link-up) and marks
/// the mouse asleep after silence without ever fabricating 0% or stale live percentages.
/// </summary>
public sealed class XentaDeviceTracker
{
    public static readonly TimeSpan AsleepTimeout = TimeSpan.FromSeconds(15);

    private readonly object _lock = new();
    private XentaFrameParseResult? _pendingFrame;
    private XentaFrameParseResult? _confirmedReading;
    private byte? _lastModelCode;
    private string? _lastModelName;
    private string? _lastBrandName;
    private int? _lastKnownBatteryPercent;
    private DateTime? _lastFrameUtc;
    private bool _isOnline;

    /// <summary>
    /// Feeds a raw HID input report into the tracker. Returns <c>true</c> if the observable device
    /// state changed in a way that warrants pushing a UI refresh immediately.
    /// </summary>
    public bool FeedReport(ReadOnlySpan<byte> report, DateTime utcNow)
    {
        var parsed = UsbHidWirelessBatteryProvider.TryParseXentaReport(report);
        if (parsed is null)
            return false;

        lock (_lock)
        {
            bool changed = false;

            if (!_isOnline)
            {
                _isOnline = true;
                changed = true;
            }

            _lastFrameUtc = utcNow;

            if (_lastModelCode != parsed.ModelCode)
            {
                _lastModelCode = parsed.ModelCode;
                if (!string.IsNullOrWhiteSpace(parsed.ModelName))
                    _lastModelName = parsed.ModelName;
                if (!string.IsNullOrWhiteSpace(parsed.BrandName))
                    _lastBrandName = parsed.BrandName;
                changed = true;
            }

            if (!parsed.IsKnownModel)
                return changed;

            if (_pendingFrame is not null && FramesAgree(_pendingFrame, parsed))
            {
                if (_confirmedReading is null || !FramesAgree(_confirmedReading, parsed))
                {
                    _confirmedReading = parsed;
                    if (!parsed.IsOnExternalPower && parsed.BatteryPercent is >= 1 and <= 100)
                        _lastKnownBatteryPercent = parsed.BatteryPercent;
                    changed = true;
                }
            }

            _pendingFrame = parsed;
            return changed;
        }
    }

    /// <summary>
    /// Evaluates silence timeout. Returns <c>true</c> when transitioning from online to asleep.
    /// </summary>
    public bool EvaluateTimeout(DateTime utcNow)
    {
        lock (_lock)
        {
            if (!_isOnline || !_lastFrameUtc.HasValue)
                return false;

            if ((utcNow - _lastFrameUtc.Value) < AsleepTimeout)
                return false;

            _isOnline = false;
            _pendingFrame = null;
            _confirmedReading = null;
            return true;
        }
    }

    public XentaTrackerSnapshot Snapshot(DateTime utcNow)
    {
        lock (_lock)
        {
            if (_isOnline && _lastFrameUtc.HasValue && (utcNow - _lastFrameUtc.Value) >= AsleepTimeout)
            {
                _isOnline = false;
                _pendingFrame = null;
                _confirmedReading = null;
            }

            return new XentaTrackerSnapshot(
                IsOnline: _isOnline,
                ModelCode: _lastModelCode,
                ModelName: _lastModelName,
                BrandName: _lastBrandName,
                ConfirmedReading: _confirmedReading,
                LastKnownBatteryPercent: _lastKnownBatteryPercent,
                LastFrameUtc: _lastFrameUtc);
        }
    }

    private static bool FramesAgree(XentaFrameParseResult a, XentaFrameParseResult b)
    {
        return a.ModelCode == b.ModelCode
            && a.IsOnExternalPower == b.IsOnExternalPower
            && a.BatteryPercent == b.BatteryPercent;
    }
}

public sealed record XentaTrackerSnapshot(
    bool IsOnline,
    byte? ModelCode,
    string? ModelName,
    string? BrandName,
    XentaFrameParseResult? ConfirmedReading,
    int? LastKnownBatteryPercent,
    DateTime? LastFrameUtc);

/// <summary>
/// Non-invasive, read-only native Win32 USB-HID battery provider for 2.4 GHz wireless dongles that Windows
/// does not expose via DEVPKEY_Device_BatteryLevel or BLE GATT:
///   1. Xenta 2.4 GHz receivers (VID 0x1D57, PID 0xFA60 / 0xFA65 &amp; wired cable PIDs — Attack Shark X3/X11/X6/V3/X8,
///      Delux, Inphic, FURYCUBE, MAMBASNAKE, IO Nova): strictly passive read-only listener on Usage Page 0x000A
///      (sends ZERO bytes to the receiver).
///   2. Royuan / Rongyuan 2.4 GHz receivers (VID 0x3151 PID 0x4011 Epomaker TH80 SE, plus sibling Rongyuan/Akko/
///      Attack Shark receivers): single read-only 0xF7 status feature report on vendor Usage Page 0xFFFF Usage 0x0002.
/// Opens handles with FILE_SHARE_READ | FILE_SHARE_WRITE so official software and input are never blocked.
/// </summary>
public sealed class UsbHidWirelessBatteryProvider : IDisposable
{
    public const ushort XentaVendorId = 0x1D57;
    public const ushort XentaReceiverPid = 0xFA60;
    public const ushort XentaReceiver8KPid = 0xFA65;
    public const ushort XentaStatusUsagePage = 0x000A;
    public const ushort XentaVendorUsagePage = 0xFF00;
    public const ushort XentaVendorUsage = 0x0001;
    public const byte XentaReportId = 0x03;

    public const ushort RoyuanVendorId = 0x3151;
    public const ushort RoyuanTh80ReceiverPid = 0x4011;
    public const ushort RoyuanTh80CablePid = 0x4015;
    public const ushort RoyuanEpomaker5038Pid = 0x5038;
    public const ushort RoyuanEpomaker5038CablePid = 0x5030;
    public const ushort RongyuanUsagePage = 0xFFFF;
    public const ushort RongyuanUsage = 0x0002;
    public const byte RongyuanStatusOpcode = 0xF7;
    public const byte RongyuanStatusChecksum = 0x08; // 0xFF - (0xF7 & 0xFF)

    private static readonly HashSet<ushort> XentaReceiverPids =
    [
        XentaReceiverPid,
        XentaReceiver8KPid
    ];

    // Wired cable PIDs for Xenta mice (take over quiet receiver slot as Charging)
    private static readonly HashSet<ushort> XentaWiredPids =
    [
        0xFA55, // Attack Shark X11 cable
        0x2155, // Attack Shark cable
        0xFA71, // Delux M600 Pro cable
        0x2126, // Attack Shark X8 Pro cable (8K receiver)
        0x2015, // IO Nova SE cable
        0x212C  // FURYCUBE / Attack Shark G3 Pro cable
    ];

    private static readonly Dictionary<byte, (string ModelName, string Brand, bool UsesTensScale)> XentaModels = new()
    {
        [0x4D] = ("Attack Shark X3", "Attack Shark", false),
        [0x01] = ("Attack Shark X3 Pro", "Attack Shark", false),
        [0x4E] = ("Attack Shark X3 Max", "Attack Shark", false),
        [0x55] = ("Attack Shark X11", "Attack Shark", false),
        [0x07] = ("Attack Shark X11 SE", "Attack Shark", false),
        [0xBE] = ("Attack Shark X11 Pro", "Attack Shark", false),
        [0x10] = ("Attack Shark X3 / X6 / R1", "Attack Shark", true),
        [0x85] = ("Attack Shark X3 / X6", "Attack Shark", false),
        [0xB1] = ("Attack Shark X1", "Attack Shark", false),
        [0xE5] = ("Attack Shark V3 Pro", "Attack Shark", false),
        [0xEA] = ("Attack Shark V3", "Attack Shark", false),
        [0x24] = ("Attack Shark V6", "Attack Shark", false),
        [0x08] = ("Attack Shark X8 Pro", "Attack Shark", false),
        [0x02] = ("Attack Shark X8 SE", "Attack Shark", false),
        [0x06] = ("Attack Shark X8 Plus", "Attack Shark", false),
        [0x0E] = ("Attack Shark G3 Pro", "Attack Shark", false),
        [0x20] = ("Delux M600 Pro", "Delux", false),
        [0x30] = ("Delux M900 Pro", "Delux", false),
        [0x50] = ("Delux M900 Pro", "Delux", false),
        [0x3D] = ("Delux M900 Mini", "Delux", false),
        [0x66] = ("FURYCUBE G3", "FURYCUBE", false),
        [0x05] = ("FURYCUBE F1 Pro / F3", "FURYCUBE", false),
        [0xC2] = ("FURYCUBE F1", "FURYCUBE", false),
        [0xC3] = ("FURYCUBE G9", "FURYCUBE", false),
        [0xC9] = ("FURYCUBE G9 PRO", "FURYCUBE", false),
        [0x77] = ("FURYCUBE G11", "FURYCUBE", false),
        [0x9F] = ("FURYCUBE G13S", "FURYCUBE", false),
        [0x47] = ("IO Nova SE", "IO Nova", false),
        [0x73] = ("Inphic IN10R MAX", "Inphic", false),
        [0x74] = ("Inphic IN10 MAX", "Inphic", false),
        [0x95] = ("Inphic In9 Pro", "Inphic", false),
        [0x41] = ("Inphic IN6", "Inphic", false),
        [0x92] = ("Inphic IN6 SE", "Inphic", false),
        [0x42] = ("Inphic IN9", "Inphic", false),
        [0x90] = ("Inphic IN9 Ultra", "Inphic", false),
        [0x93] = ("Inphic IN10", "Inphic", false),
        [0x99] = ("Inphic INX", "Inphic", false),
        [0xBC] = ("MAMBASNAKE M3", "MAMBASNAKE", false),
    };

    // Models where levels <= 10 may be tens-encoded (unproven on hardware) — refuse <= 10 rather than misreporting
    private static readonly HashSet<byte> XentaScaleUnprovenCodes = [0x24, 0x85];

    // Verified Royuan / Rongyuan 2.4 GHz receivers: (vid << 16) | pid
    private static readonly HashSet<uint> RongyuanReceivers =
    [
        0x0DB0197E, 0x0DB08E9A,
        0x145F0376, 0x145F038D,
        0x14A5C045,
        0x25AA2008, 0x25AA4008, 0x25AA4018,
        0x31514011, // Epomaker TH80 SE / Royuan 2.4G receiver
        0x31514014, 0x31514017, 0x31514021, 0x31514027, 0x3151402D, 0x31514038,
        0x31515006, 0x31515007, 0x31515008, 0x31515020, 0x31515026, 0x3151502B,
        0x31515031, 0x31515037, 0x31515038, 0x3151503D, 0x3151503F, 0x31515040,
        0x31515042, 0x31515045, 0x3151504B, 0x3151504E, 0x31515050, 0x31515052,
        0x31515055, 0x3151505A,
        0x342DE3E0, 0x342DE3E1, 0x342DE3E2, 0x342DE3E6, 0x342DE3E7, 0x342DE3E8,
        0x342DE3F5, 0x342DE3F6, 0x342DE3F7, 0x342DE3FB, 0x342DE3FC, 0x342DE3FD,
        0x347AA302, 0x347AA305,
        0x374AA205, 0x374AA217, 0x374AA220, 0x374AA223, 0x374AA226, 0x374AA229,
        0x374AA234, 0x374AA237, 0x374AA251, 0x374AA263, 0x374AA268, 0x374AA311,
        0x374AA314, 0x374AA319, 0x374AA322, 0x374AA329, 0x374AA355,
        0x379A1804, 0x379A1807,
        0x38A90002,
        0x38EE0000, 0x38EE0002, 0x38EE0004, 0x38EE0039,
        0x391D1A04, 0x391D1A08, 0x391D1A0E, 0x391D1A13, 0x391D1A25, 0x391D1A2B,
        0x391D1A34, 0x391D2017, 0x391D2A05,
        0x39AB7000, 0x39AB7003, 0x39AB7006, 0x39AB7007, 0x39AB7008, 0x39AB7009
    ];

    // Keyboard receivers that should be shown in keyboard slot even while asleep
    private static readonly HashSet<uint> KnownKeyboardReceivers =
    [
        0x31514011,
        0x31515006,
        0x31515026,
        0x31515038
    ];

    // Receiver -> paired wired keyboard USB cable PID (for detecting active USB charging)
    private static readonly Dictionary<uint, uint> RongyuanKeyboardCableByReceiver = new()
    {
        [0x31514011] = 0x31514015,
        [0x31515038] = 0x31515030
    };

    private static readonly HashSet<uint> RongyuanKnownCablePids =
    [
        0x31514015,
        0x31515030
    ];

    private static readonly Dictionary<uint, string> KnownRongyuanMouseNames = new()
    {
        [0x3151402D] = "Attack Shark R3"
    };

    private static readonly Regex PathVidPidRegex = new(
        @"vid_([0-9a-f]{4})&pid_([0-9a-f]{4})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PathMiRegex = new(
        @"&mi_([0-9a-f]{2})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly Action? _onPushUpdate;
    private readonly ConcurrentDictionary<string, XentaListenerSession> _xentaListeners = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (int LastPercent, DateTime SeenUtc)> _rongyuanSlotHistory = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (int LastPercent, DateTime SeenUtc)> _gameSirSlotHistory = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _syncLock = new();
    private bool _disposed;

    public UsbHidWirelessBatteryProvider(Action? onPushUpdate = null)
    {
        _onPushUpdate = onPushUpdate;
    }

    public static uint MakeVidPidKey(ushort vid, ushort pid) => ((uint)vid << 16) | pid;

    public static bool IsSupportedHidVidPid(ushort vid, ushort pid)
    {
        if (vid == XentaVendorId && (XentaReceiverPids.Contains(pid) || XentaWiredPids.Contains(pid)))
            return true;

        if (GameSirHidBatteryProtocol.IsSupportedVidPid(vid, pid))
            return true;

        uint key = MakeVidPidKey(vid, pid);
        return RongyuanReceivers.Contains(key) || RongyuanKnownCablePids.Contains(key);
    }

    /// <summary>
    /// Pure parser for 5-byte Xenta passive input reports:
    ///   [0x03, modelCode, 0x40|0x41|0x43, state, level]
    /// Returns <c>null</c> if the report is not a Xenta battery frame.
    /// </summary>
    public static XentaFrameParseResult? TryParseXentaReport(ReadOnlySpan<byte> report)
    {
        if (report.Length < 5)
            return null;

        if (report[0] != XentaReportId)
            return null;

        byte frameType = report[2];
        if (frameType is not (0x40 or 0x41 or 0x43))
            return null;

        byte code = report[1];
        byte state = report[3];
        int rawLevel = report[4];

        if (!XentaModels.TryGetValue(code, out var modelInfo))
        {
            return new XentaFrameParseResult(
                ModelCode: code,
                ModelName: null,
                BrandName: null,
                IsKnownModel: false,
                IsOnExternalPower: false,
                BatteryPercent: null);
        }

        if (modelInfo.UsesTensScale)
        {
            // Model 0x10 (Attack Shark X6 / R1): state byte is DPI stage, level is 1..10 in 10% increments
            if (rawLevel > 10)
                return null;

            return new XentaFrameParseResult(
                ModelCode: code,
                ModelName: modelInfo.ModelName,
                BrandName: modelInfo.Brand,
                IsKnownModel: true,
                IsOnExternalPower: false,
                BatteryPercent: rawLevel == 0 ? null : rawLevel * 10);
        }

        if (state == 0x01)
        {
            if (rawLevel > 100)
                return null;

            // 0 means not measured yet (never fabricate 0%); unproven scale codes <= 10 are also withheld
            bool validLevel = rawLevel >= 1 && !(XentaScaleUnprovenCodes.Contains(code) && rawLevel <= 10);
            return new XentaFrameParseResult(
                ModelCode: code,
                ModelName: modelInfo.ModelName,
                BrandName: modelInfo.Brand,
                IsKnownModel: true,
                IsOnExternalPower: false,
                BatteryPercent: validLevel ? rawLevel : null);
        }

        if (state is 0x02 or 0x03)
        {
            // External power (USB cable / charging dock): hardware freezes the numeric level, so withhold percentage
            return new XentaFrameParseResult(
                ModelCode: code,
                ModelName: modelInfo.ModelName,
                BrandName: modelInfo.Brand,
                IsKnownModel: true,
                IsOnExternalPower: true,
                BatteryPercent: null);
        }

        return null;
    }

    /// <summary>
    /// Builds the read-only Royuan / Rongyuan 0xF7 status feature report (with Report ID 0x00 and Bit7 checksum 0x08).
    /// </summary>
    public static byte[] BuildRongyuanStatusRequest(int reportLength = 65)
    {
        int len = Math.Clamp(reportLength, 65, 4096);
        var buf = new byte[len];
        buf[0] = 0x00; // Report ID 0
        buf[1] = RongyuanStatusOpcode; // 0xF7
        buf[8] = RongyuanStatusChecksum; // Bit7 checksum: 0xFF - (0xF7 & 0xFF) = 0x08
        return buf;
    }

    /// <summary>
    /// Pure parser for Royuan / Rongyuan 0xF7 status feature replies (either 65 bytes with leading Report ID 0x00
    /// or 64 raw payload bytes). Rejects empty/all-zero replies and out-of-range battery values.
    /// </summary>
    public static RongyuanStatusReply? TryParseRongyuanStatusReply(ReadOnlySpan<byte> report)
    {
        ReadOnlySpan<byte> frame;
        if (report.Length >= 65 && report[0] == 0x00)
            frame = report.Slice(1, 64);
        else if (report.Length >= 64)
            frame = report.Slice(0, 64);
        else if (report.Length >= 8 && report[0] == 0x00)
            frame = report.Slice(1);
        else
            return null;

        if (frame.Length < 7)
            return null;

        // All zeros in [1..5] means the receiver has not populated the status buffer yet
        if ((frame[1] | frame[2] | frame[3] | frame[4] | frame[5]) == 0)
            return null;

        bool kbOnline = frame[3] == 0;
        bool mouseOnline = frame[4] == 0;
        int? kbPct = kbOnline && frame[1] is >= 1 and <= 100 ? frame[1] : null;
        int? mousePct = mouseOnline && frame[2] is >= 1 and <= 100 ? frame[2] : null;

        return new RongyuanStatusReply(
            RelayedReplyWaiting: frame[0] == 1,
            KeyboardBatteryPercent: kbPct,
            MouseBatteryPercent: mousePct,
            KeyboardOnline: kbOnline,
            MouseOnline: mouseOnline,
            ReceiverReadyToRelay: frame[5] == 1,
            DeviceMask: frame[6]);
    }

    public static bool TryParseVidPidFromHidPath(string? path, out ushort vid, out ushort pid)
    {
        vid = 0;
        pid = 0;
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var m = PathVidPidRegex.Match(path);
        if (!m.Success)
            return false;

        return ushort.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, null, out vid)
            && ushort.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.HexNumber, null, out pid);
    }

    public static int ExtractInterfaceNumber(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return -1;

        var m = PathMiRegex.Match(path);
        return m.Success && int.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, null, out int mi)
            ? mi
            : -1;
    }

    /// <summary>
    /// Polls all currently attached supported 2.4 GHz USB-HID wireless receivers (Xenta + Royuan/Rongyuan),
    /// synchronizing passive Xenta listeners as dongles arrive or depart.
    /// </summary>
    public async Task<IReadOnlyList<WirelessDeviceRawObservation>> PollAsync(CancellationToken ct)
    {
        if (_disposed || !OperatingSystem.IsWindows())
            return Array.Empty<WirelessDeviceRawObservation>();

        var observations = new List<WirelessDeviceRawObservation>();
        var hidDevices = EnumerateSupportedHidCollections();
        DateTime utcNow = DateTime.UtcNow;

        // 1. Xenta 2.4 GHz receivers & wired cable PIDs (passive read-only listener)
        try
        {
            observations.AddRange(PollXentaDevices(hidDevices, utcNow));
        }
        catch
        {
            // Non-fatal: isolate Xenta errors from Rongyuan polling
        }

        // 2. Royuan / Rongyuan 2.4 GHz receivers (read-only 0xF7 status feature report)
        try
        {
            var rongyuanObs = await PollRongyuanDevicesAsync(hidDevices, utcNow, ct).ConfigureAwait(false);
            observations.AddRange(rongyuanObs);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Non-fatal
        }

        // 3. GameSir 2.4 GHz / USB-HID controllers (Nova / Nova 2 Lite, Cyclone 2/3, G7 Pro, Sapjoy)
        try
        {
            observations.AddRange(PollGameSirDevices(hidDevices, utcNow, ct));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Non-fatal
        }

        return observations;
    }

    public void StopListeners()
    {
        lock (_syncLock)
        {
            foreach (var kvp in _xentaListeners)
                kvp.Value.Dispose();
            _xentaListeners.Clear();
        }
    }

    #region Xenta Passive Listener Management

    private List<WirelessDeviceRawObservation> PollXentaDevices(List<HidCollectionInfo> allDevices, DateTime utcNow)
    {
        var xentaStatusCollections = allDevices
            .Where(d => d.VendorId == XentaVendorId
                && (XentaReceiverPids.Contains(d.ProductId) || XentaWiredPids.Contains(d.ProductId))
                && IsXentaStatusCollection(d))
            .ToList();

        var activePaths = new HashSet<string>(xentaStatusCollections.Select(d => d.DevicePath), StringComparer.OrdinalIgnoreCase);

        // Stop and prune listeners for unplugged receivers/cables
        lock (_syncLock)
        {
            foreach (var existingPath in _xentaListeners.Keys.ToList())
            {
                if (!activePaths.Contains(existingPath) && _xentaListeners.TryRemove(existingPath, out var dead))
                    dead.Dispose();
            }

            // Ensure a passive listener is running for each attached status collection
            foreach (var col in xentaStatusCollections)
            {
                if (_xentaListeners.TryGetValue(col.DevicePath, out var existing))
                {
                    if (!existing.IsRunning)
                    {
                        existing.Dispose();
                        _xentaListeners.TryRemove(col.DevicePath, out _);
                    }
                    else
                    {
                        continue;
                    }
                }

                var session = new XentaListenerSession(col, _onPushUpdate);
                session.Start();
                _xentaListeners[col.DevicePath] = session;
            }
        }

        // Build observations from receiver and wired sessions
        var receivers = xentaStatusCollections
            .Where(d => XentaReceiverPids.Contains(d.ProductId))
            .GroupBy(d => d.ProductId)
            .Select(g => PickBestXentaCollection(g))
            .ToList();

        var wired = xentaStatusCollections
            .Where(d => XentaWiredPids.Contains(d.ProductId))
            .GroupBy(d => d.ProductId)
            .Select(g => PickBestXentaCollection(g))
            .ToList();

        var receiverSnapshots = receivers
            .Select(col => (Col: col, Snap: GetXentaSnapshot(col.DevicePath, utcNow), Err: GetXentaError(col.DevicePath)))
            .ToList();

        var wiredSnapshots = wired
            .Select(col => (Col: col, Snap: GetXentaSnapshot(col.DevicePath, utcNow), Err: GetXentaError(col.DevicePath)))
            .ToList();

        var observations = new List<WirelessDeviceRawObservation>();
        var receiverTakenByCable = new HashSet<ushort>();

        // If a wired Xenta mouse is actively reporting on cable while its matching receiver is silent,
        // fold it into that receiver's stable slot as Charging (no duplicate cards).
        foreach (var w in wiredSnapshots)
        {
            if (!w.Snap.IsOnline)
                continue;

            ushort expectedReceiverPid = w.Col.ProductId == 0x2126 ? XentaReceiver8KPid : XentaReceiverPid;
            bool matchedQuietReceiver = receiverSnapshots.Any(r =>
                r.Col.ProductId == expectedReceiverPid
                && !r.Snap.IsOnline
                && !receiverTakenByCable.Contains(r.Col.ProductId));

            ushort slotPid = matchedQuietReceiver ? expectedReceiverPid : w.Col.ProductId;
            if (matchedQuietReceiver)
                receiverTakenByCable.Add(expectedReceiverPid);

            observations.Add(BuildXentaObservation(slotPid, w.Col, w.Snap, w.Err, onUsbCable: true));
        }

        foreach (var r in receiverSnapshots)
        {
            if (receiverTakenByCable.Contains(r.Col.ProductId))
                continue;

            observations.Add(BuildXentaObservation(r.Col.ProductId, r.Col, r.Snap, r.Err, onUsbCable: false));
        }

        return observations;
    }

    private static bool IsXentaStatusCollection(HidCollectionInfo col)
    {
        if (col.InputReportByteLength < 5)
            return false;

        if (col.UsagePage == XentaStatusUsagePage)
            return true;

        // Alternate firmware on 8K FA65 receiver uses FF00:0001
        if (col.ProductId == XentaReceiver8KPid
            && col.UsagePage == XentaVendorUsagePage
            && col.Usage == XentaVendorUsage)
        {
            return true;
        }

        return false;
    }

    private static HidCollectionInfo PickBestXentaCollection(IEnumerable<HidCollectionInfo> group)
    {
        // Prefer UsagePage 0x000A over fallback FF00:0001
        return group
            .OrderByDescending(c => c.UsagePage == XentaStatusUsagePage)
            .ThenBy(c => c.InterfaceNumber < 0 ? 99 : c.InterfaceNumber)
            .First();
    }

    private XentaTrackerSnapshot GetXentaSnapshot(string path, DateTime utcNow)
    {
        if (_xentaListeners.TryGetValue(path, out var session))
            return session.Tracker.Snapshot(utcNow);

        return new XentaTrackerSnapshot(false, null, null, null, null, null, null);
    }

    private string? GetXentaError(string path)
    {
        return _xentaListeners.TryGetValue(path, out var session) ? session.LastError : null;
    }

    private static WirelessDeviceRawObservation BuildXentaObservation(
        ushort slotPid,
        HidCollectionInfo col,
        XentaTrackerSnapshot snap,
        string? listenerError,
        bool onUsbCable)
    {
        string stableKey = $"xenta:{XentaVendorId:x4}:{slotPid:x4}";
        string hwId = $@"USB\VID_{XentaVendorId:X4}&PID_{slotPid:X4}";

        string name = !string.IsNullOrWhiteSpace(snap.ModelName)
            ? snap.ModelName
            : !string.IsNullOrWhiteSpace(snap.BrandName)
                ? $"{snap.BrandName} Wireless Mouse"
                : IsDescriptiveProductName(col.ProductName)
                    ? col.ProductName!
                    : "Attack Shark / Xenta 2.4G Mouse";

        string manufacturer = !string.IsNullOrWhiteSpace(snap.BrandName)
            ? snap.BrandName
            : !string.IsNullOrWhiteSpace(col.ManufacturerName)
                ? col.ManufacturerName!
                : "Attack Shark / Xenta";

        string? model = snap.ModelCode.HasValue
            ? (snap.ModelName is not null ? $"{snap.ModelName} (0x{snap.ModelCode.Value:X2})" : $"Xenta 0x{snap.ModelCode.Value:X2}")
            : $"Xenta 2.4G ({slotPid:X4})";

        string source = onUsbCable ? "USB-HID (Xenta Cable)" : "USB-HID 2.4 GHz (Xenta)";

        if (!snap.IsOnline)
        {
            string note = !string.IsNullOrWhiteSpace(listenerError)
                ? $"Xenta {XentaVendorId:X4}:{slotPid:X4} — {listenerError}"
                : snap.LastKnownBatteryPercent.HasValue
                    ? $"Mouse in standby / inattivo (ultimo rilevamento: {snap.LastKnownBatteryPercent.Value}%) — muovi il mouse per aggiornare"
                    : $"Ricevitore 2.4 GHz rilevato ({XentaVendorId:X4}:{slotPid:X4}, passivo) — muovi il mouse per leggere la batteria";

            return new WirelessDeviceRawObservation(
                RawDeviceId: stableKey,
                OriginalName: name,
                Kind: WirelessDeviceKind.Mouse,
                ConnectionType: WirelessConnectionType.UsbHid,
                IsConnected: false,
                BatteryPercent: null,
                ChargingState: WirelessChargingState.Unknown,
                Source: source,
                HardwareId: hwId,
                SerialOrMac: stableKey,
                Manufacturer: manufacturer,
                Model: model,
                DiagnosticNotes: note);
        }

        var confirmed = snap.ConfirmedReading;
        if (confirmed is null)
        {
            return new WirelessDeviceRawObservation(
                RawDeviceId: stableKey,
                OriginalName: name,
                Kind: WirelessDeviceKind.Mouse,
                ConnectionType: WirelessConnectionType.UsbHid,
                IsConnected: true,
                BatteryPercent: null,
                ChargingState: WirelessChargingState.Unknown,
                Source: source,
                HardwareId: hwId,
                SerialOrMac: stableKey,
                Manufacturer: manufacturer,
                Model: model,
                DiagnosticNotes: snap.ModelCode.HasValue && !XentaModels.ContainsKey(snap.ModelCode.Value)
                    ? $"Xenta 2.4G: modello sconosciuto (codice 0x{snap.ModelCode.Value:X2})"
                    : "Xenta 2.4G: in attesa di conferma (2 frame batteria consecutivi)");
        }

        if (confirmed.IsOnExternalPower || onUsbCable)
        {
            string chargeNote = snap.LastKnownBatteryPercent.HasValue
                ? $"In carica (percentuale bloccata dal firmware durante ricarica; prima: {snap.LastKnownBatteryPercent.Value}%)"
                : "In carica (percentuale non aggiornata dal firmware durante ricarica)";

            return new WirelessDeviceRawObservation(
                RawDeviceId: stableKey,
                OriginalName: name,
                Kind: WirelessDeviceKind.Mouse,
                ConnectionType: WirelessConnectionType.UsbHid,
                IsConnected: true,
                BatteryPercent: null,
                ChargingState: WirelessChargingState.Charging,
                Source: source,
                HardwareId: hwId,
                SerialOrMac: stableKey,
                Manufacturer: manufacturer,
                Model: model,
                DiagnosticNotes: chargeNote);
        }

        return new WirelessDeviceRawObservation(
            RawDeviceId: stableKey,
            OriginalName: name,
            Kind: WirelessDeviceKind.Mouse,
            ConnectionType: WirelessConnectionType.UsbHid,
            IsConnected: true,
            BatteryPercent: confirmed.BatteryPercent,
            ChargingState: confirmed.BatteryPercent.HasValue
                ? WirelessChargingState.Discharging
                : WirelessChargingState.Unknown,
            Source: source,
            HardwareId: hwId,
            SerialOrMac: stableKey,
            Manufacturer: manufacturer,
            Model: model,
            DiagnosticNotes: $"Xenta 2.4G passivo (UsagePage 0x{col.UsagePage:X4}, modello 0x{confirmed.ModelCode:X2})");
    }

    #endregion

    #region Royuan / Rongyuan 2.4 GHz Read-Only Feature Query

    private async Task<List<WirelessDeviceRawObservation>> PollRongyuanDevicesAsync(
        List<HidCollectionInfo> allDevices,
        DateTime utcNow,
        CancellationToken ct)
    {
        var observations = new List<WirelessDeviceRawObservation>();
        var presentVidPids = new HashSet<uint>(allDevices.Select(d => MakeVidPidKey(d.VendorId, d.ProductId)));

        var receiverGroups = allDevices
            .Where(d => RongyuanReceivers.Contains(MakeVidPidKey(d.VendorId, d.ProductId))
                && d.UsagePage == RongyuanUsagePage
                && d.Usage is RongyuanUsage or 0x0001
                && d.FeatureReportByteLength >= 8)
            .GroupBy(d => MakeVidPidKey(d.VendorId, d.ProductId))
            .ToList();

        foreach (var group in receiverGroups)
        {
            ct.ThrowIfCancellationRequested();
            uint key = group.Key;
            ushort vid = (ushort)(key >> 16);
            ushort pid = (ushort)(key & 0xFFFF);

            // Prefer interface 2 (MI_02) and Usage 0x0002 as documented by Royuan / Rongyuan receivers
            var candidates = group
                .OrderBy(c => c.InterfaceNumber == 2 ? 0 : 1)
                .ThenBy(c => c.Usage == RongyuanUsage ? 0 : 1)
                .ThenBy(c => c.InterfaceNumber < 0 ? 99 : c.InterfaceNumber)
                .ToList();

            RongyuanStatusReply? reply = null;
            HidCollectionInfo chosenCol = candidates[0];
            string? queryError = null;

            foreach (var col in candidates)
            {
                ct.ThrowIfCancellationRequested();
                var (parsed, err) = await QueryRongyuanStatusAsync(col, ct).ConfigureAwait(false);
                if (parsed is not null)
                {
                    reply = parsed;
                    chosenCol = col;
                    queryError = null;
                    break;
                }
                queryError ??= err;
            }

            bool kbCableConnected = RongyuanKeyboardCableByReceiver.TryGetValue(key, out uint cableKey)
                && presentVidPids.Contains(cableKey);

            string kbSlotId = $"royuan:{vid:x4}:{pid:x4}:keyboard";
            string mouseSlotId = $"royuan:{vid:x4}:{pid:x4}:mouse";
            string hwId = $@"USB\VID_{vid:X4}&PID_{pid:X4}";

            // Keyboard slot
            bool kbShouldList = (reply?.KeyboardOnline ?? false)
                || (reply?.DeviceMask is 1 or 3)
                || KnownKeyboardReceivers.Contains(key)
                || kbCableConnected
                || _rongyuanSlotHistory.ContainsKey(kbSlotId);

            if (kbShouldList)
            {
                bool kbOnline = (reply?.KeyboardOnline ?? false) || kbCableConnected;
                int? kbLevel = reply?.KeyboardBatteryPercent;

                // On 5038 cable mode the battery reading jumps artificially; only 4011 keeps level on cable
                if (kbCableConnected && pid == RoyuanEpomaker5038Pid)
                    kbLevel = null;

                if (kbLevel.HasValue)
                    _rongyuanSlotHistory[kbSlotId] = (kbLevel.Value, utcNow);

                WirelessChargingState kbCharging = kbCableConnected
                    ? (kbLevel == 100 ? WirelessChargingState.FullyCharged : WirelessChargingState.Charging)
                    : (kbOnline && kbLevel.HasValue ? WirelessChargingState.Discharging : WirelessChargingState.Unknown);

                string kbName = ResolveRongyuanKeyboardName(vid, pid, chosenCol.ProductName);
                string kbManufacturer = ResolveRongyuanManufacturer(vid, pid, chosenCol.ManufacturerName);

                string kbNote;
                if (kbCableConnected)
                {
                    kbNote = kbLevel.HasValue
                        ? $"Royuan 2.4G + cavo USB collegato (in carica, {kbLevel.Value}%)"
                        : "Royuan cavo USB collegato (in carica)";
                }
                else if (kbOnline)
                {
                    kbNote = kbLevel.HasValue
                        ? $"Royuan/Rongyuan 2.4G (0xF7 OK, MI_{chosenCol.InterfaceNumber:D2}, mask={reply!.DeviceMask})"
                        : $"Royuan/Rongyuan 2.4G connessa (livello batteria non ancora riportato dal ricevitore)";
                }
                else if (reply is not null)
                {
                    kbNote = _rongyuanSlotHistory.TryGetValue(kbSlotId, out var prev)
                        ? $"Tastiera in standby / spenta (ultimo rilevamento: {prev.LastPercent}%)"
                        : "Tastiera in standby / fuori portata (premi un tasto per svegliarla)";
                }
                else
                {
                    kbNote = $"Ricevitore {vid:X4}:{pid:X4} rilevato — {queryError ?? "nessuna risposta 0xF7"}";
                }

                observations.Add(new WirelessDeviceRawObservation(
                    RawDeviceId: kbSlotId,
                    OriginalName: kbName,
                    Kind: WirelessDeviceKind.Keyboard,
                    ConnectionType: WirelessConnectionType.UsbHid,
                    IsConnected: kbOnline,
                    BatteryPercent: kbOnline ? kbLevel : null,
                    ChargingState: kbCharging,
                    Source: kbCableConnected ? "USB-HID (Royuan Cable)" : "USB-HID 2.4 GHz (Royuan)",
                    HardwareId: hwId,
                    SerialOrMac: kbSlotId,
                    Manufacturer: kbManufacturer,
                    Model: $"2.4G Receiver ({vid:X4}:{pid:X4})",
                    DiagnosticNotes: kbNote));
            }

            // Mouse slot (only listed if paired/online, known mouse receiver, or previously seen online)
            bool mouseShouldList = (reply?.MouseOnline ?? false)
                || (reply?.DeviceMask is 2 or 3)
                || KnownRongyuanMouseNames.ContainsKey(key)
                || _rongyuanSlotHistory.ContainsKey(mouseSlotId);

            if (mouseShouldList)
            {
                bool mouseOnline = reply?.MouseOnline ?? false;
                int? mouseLevel = reply?.MouseBatteryPercent;
                if (mouseLevel.HasValue)
                    _rongyuanSlotHistory[mouseSlotId] = (mouseLevel.Value, utcNow);

                string mouseName = ResolveRongyuanMouseName(key, chosenCol.ProductName);
                string mouseNote = mouseOnline
                    ? $"Rongyuan 2.4G mouse (0xF7 OK, MI_{chosenCol.InterfaceNumber:D2})"
                    : (_rongyuanSlotHistory.TryGetValue(mouseSlotId, out var prev)
                        ? $"Mouse in standby / spento (ultimo rilevamento: {prev.LastPercent}%)"
                        : "Mouse in standby / offline");

                observations.Add(new WirelessDeviceRawObservation(
                    RawDeviceId: mouseSlotId,
                    OriginalName: mouseName,
                    Kind: WirelessDeviceKind.Mouse,
                    ConnectionType: WirelessConnectionType.UsbHid,
                    IsConnected: mouseOnline,
                    BatteryPercent: mouseOnline ? mouseLevel : null,
                    ChargingState: mouseOnline && mouseLevel.HasValue
                        ? WirelessChargingState.Discharging
                        : WirelessChargingState.Unknown,
                    Source: "USB-HID 2.4 GHz (Rongyuan)",
                    HardwareId: hwId,
                    SerialOrMac: mouseSlotId,
                    Manufacturer: ResolveRongyuanManufacturer(vid, pid, chosenCol.ManufacturerName),
                    Model: $"2.4G Receiver ({vid:X4}:{pid:X4})",
                    DiagnosticNotes: mouseNote));
            }
        }

        return observations;
    }

    private static async Task<(RongyuanStatusReply? Reply, string? Error)> QueryRongyuanStatusAsync(
        HidCollectionInfo col,
        CancellationToken ct)
    {
        IntPtr handle = CreateFileW(
            col.DevicePath,
            GenericRead | GenericWrite,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            0,
            IntPtr.Zero);

        if (handle == InvalidHandleValue)
        {
            // Fallback to metadata-only handle (0 access): Windows HID feature IOCTLs still work without exclusive access
            handle = CreateFileW(
                col.DevicePath,
                0,
                FileShareRead | FileShareWrite,
                IntPtr.Zero,
                OpenExisting,
                0,
                IntPtr.Zero);
        }

        if (handle == InvalidHandleValue)
        {
            int err = Marshal.GetLastWin32Error();
            return (null, $"apertura HID fallita (Win32 error {err})");
        }

        try
        {
            int reportLen = Math.Clamp(col.FeatureReportByteLength, 65, 4096);
            byte[] request = BuildRongyuanStatusRequest(reportLen);
            byte[] replyBuf = new byte[reportLen];

            for (int attempt = 0; attempt < 3; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                if (attempt > 0)
                    await Task.Delay(80, ct).ConfigureAwait(false);

                if (!HidD_SetFeature(handle, request, (uint)request.Length))
                {
                    int err = Marshal.GetLastWin32Error();
                    return (null, $"HidD_SetFeature rifiutato (Win32 error {err})");
                }

                await Task.Delay(25, ct).ConfigureAwait(false);

                Array.Clear(replyBuf, 0, replyBuf.Length);
                replyBuf[0] = 0x00; // Report ID 0
                if (!HidD_GetFeature(handle, replyBuf, (uint)replyBuf.Length))
                    continue;

                var parsed = TryParseRongyuanStatusReply(replyBuf);
                if (parsed is not null)
                    return (parsed, null);
            }

            return (null, "nessuna risposta valida al comando 0xF7");
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static string ResolveRongyuanKeyboardName(ushort vid, ushort pid, string? productString)
    {
        if (IsDescriptiveProductName(productString))
            return productString!.Trim();

        if (vid == RoyuanVendorId && pid == RoyuanTh80ReceiverPid)
            return "Epomaker / Royuan 2.4G Keyboard";

        if (vid == RoyuanVendorId && pid == RoyuanEpomaker5038Pid)
            return "Epomaker 2.4G Keyboard";

        return "Rongyuan 2.4G Keyboard";
    }

    private static string ResolveRongyuanMouseName(uint vidPidKey, string? productString)
    {
        if (IsDescriptiveProductName(productString))
            return productString!.Trim();

        if (KnownRongyuanMouseNames.TryGetValue(vidPidKey, out var known))
            return known;

        return "Rongyuan 2.4G Mouse";
    }

    private static string ResolveRongyuanManufacturer(ushort vid, ushort pid, string? manufacturerString)
    {
        if (IsDescriptiveProductName(manufacturerString))
            return manufacturerString!.Trim();

        if (vid == RoyuanVendorId && (pid == RoyuanTh80ReceiverPid || pid == RoyuanEpomaker5038Pid))
            return "Epomaker / Royuan";

        return "Royuan / Rongyuan";
    }

    private static bool IsDescriptiveProductName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        string n = name.Trim().ToLowerInvariant();
        if (n.Length < 3)
            return false;

        string[] genericNames =
        [
            "2.4g wireless device",
            "2.4g wireless receiver",
            "2.4g receiver",
            "usb-hid keyboard",
            "usb keyboard",
            "usb mouse",
            "2.4g wireless mouse",
            "2.4g wireless keyboard",
            "wireless receiver",
            "gaming keyboard",
            "gaming mouse",
            "hid keyboard device",
            "hid-compliant mouse",
            "dispositivo di input usb"
        ];

        return !genericNames.Contains(n);
    }

    #endregion

    #region GameSir 2.4 GHz / USB-HID Read-Only Controller Battery Query

    private List<WirelessDeviceRawObservation> PollGameSirDevices(
        List<HidCollectionInfo> allDevices,
        DateTime utcNow,
        CancellationToken ct)
    {
        var observations = new List<WirelessDeviceRawObservation>();
        var gameSirCollections = allDevices
            .Where(d => d.VendorId == GameSirHidBatteryProtocol.VendorId)
            .ToList();

        if (gameSirCollections.Count == 0)
            return observations;

        var seenStableSlots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool anyNovaActive = false;

        var activeGroups = gameSirCollections
            .Where(d => GameSirHidBatteryProtocol.GetModel(d.ProductId) is not null)
            .GroupBy(d => d.ProductId)
            .ToList();

        foreach (var group in activeGroups)
        {
            ct.ThrowIfCancellationRequested();
            ushort pid = group.Key;
            var model = GameSirHidBatteryProtocol.GetModel(pid)!;

            var candidates = group
                .Where(c => GameSirHidBatteryProtocol.MatchesCollection(
                    model.Protocol,
                    c.UsagePage,
                    c.Usage,
                    c.InputReportByteLength,
                    c.OutputReportByteLength))
                .OrderBy(c => c.InterfaceNumber < 0 ? 99 : c.InterfaceNumber)
                .ToList();

            GameSirBatteryReading? reading = null;
            HidCollectionInfo? chosenCol = null;

            foreach (var col in candidates)
            {
                ct.ThrowIfCancellationRequested();
                var (parsed, _) = QueryGameSirDevice(col, model.Protocol, ct);
                if (parsed is not null)
                {
                    reading = parsed;
                    chosenCol = col;
                    break;
                }
            }

            if (reading is null || chosenCol is null)
                continue;

            string slotKey = !string.IsNullOrWhiteSpace(reading.DeviceIdentity)
                ? reading.DeviceIdentity!
                : model.StableSlotKey;

            if (string.Equals(model.StableSlotKey, "gamesir:3537:nova", StringComparison.OrdinalIgnoreCase))
                anyNovaActive = true;

            if (!seenStableSlots.Add(slotKey))
                continue;

            if (reading.BatteryPercent.HasValue)
                _gameSirSlotHistory[slotKey] = (reading.BatteryPercent.Value, utcNow);

            bool charging = reading.IsCharging || model.IsUsbCable;
            WirelessChargingState chargingState = charging
                ? (reading.BatteryPercent == 100 ? WirelessChargingState.FullyCharged : WirelessChargingState.Charging)
                : (reading.BatteryPercent.HasValue ? WirelessChargingState.Discharging : WirelessChargingState.Unknown);

            string name = ResolveGameSirDisplayName(model.DefaultName, chosenCol.ProductName);
            string hwId = $@"USB\VID_{GameSirHidBatteryProtocol.VendorId:X4}&PID_{pid:X4}";
            string source = model.IsUsbCable ? "USB-HID (GameSir Cable)" : "USB-HID 2.4 GHz (GameSir)";

            string diagNote = charging && !reading.BatteryPercent.HasValue
                ? (_gameSirSlotHistory.TryGetValue(slotKey, out var prev)
                    ? $"GameSir {model.Protocol} ({pid:X4}) — in carica (livello non riportato durante la carica; ultimo: {prev.LastPercent}%)"
                    : $"GameSir {model.Protocol} ({pid:X4}) — in carica (livello non riportato dal firmware durante la carica)")
                : $"GameSir {model.Protocol} read-only (PID {pid:X4}, UsagePage 0x{chosenCol.UsagePage:X4})";

            observations.Add(new WirelessDeviceRawObservation(
                RawDeviceId: slotKey,
                OriginalName: name,
                Kind: WirelessDeviceKind.Controller,
                ConnectionType: WirelessConnectionType.UsbHid,
                IsConnected: true,
                BatteryPercent: reading.BatteryPercent,
                ChargingState: chargingState,
                Source: source,
                HardwareId: hwId,
                SerialOrMac: slotKey,
                Manufacturer: "GameSir",
                Model: $"{model.DefaultName} ({pid:X4})",
                DiagnosticNotes: diagNote));
        }

        // Idle Nova 2.4 GHz dongle (3537:2106 "Zikway HID zk") present with no active Nova pad linked yet
        bool hasIdleNovaDongle = gameSirCollections.Any(d => d.ProductId == GameSirHidBatteryProtocol.IdleNovaDonglePid);
        if (hasIdleNovaDongle && !anyNovaActive && seenStableSlots.Add("gamesir:3537:nova"))
        {
            string idleNote = _gameSirSlotHistory.TryGetValue("gamesir:3537:nova", out var prev)
                ? $"Controller spento / in standby (ultimo rilevamento: {prev.LastPercent}%) — accendi il pad per aggiornare"
                : "Ricevitore GameSir 2.4 GHz (3537:2106) rilevato — accendi il controller per leggere la batteria";

            observations.Add(new WirelessDeviceRawObservation(
                RawDeviceId: "gamesir:3537:nova",
                OriginalName: "GameSir Nova",
                Kind: WirelessDeviceKind.Controller,
                ConnectionType: WirelessConnectionType.UsbHid,
                IsConnected: false,
                BatteryPercent: null,
                ChargingState: WirelessChargingState.Unknown,
                Source: "USB-HID 2.4 GHz (GameSir)",
                HardwareId: $@"USB\VID_{GameSirHidBatteryProtocol.VendorId:X4}&PID_{GameSirHidBatteryProtocol.IdleNovaDonglePid:X4}",
                SerialOrMac: "gamesir:3537:nova",
                Manufacturer: "GameSir",
                Model: "GameSir Nova Dongle (2106)",
                DiagnosticNotes: idleNote));
        }

        return observations;
    }

    private static string ResolveGameSirDisplayName(string defaultName, string? hidProductString)
    {
        if (!string.IsNullOrWhiteSpace(hidProductString)
            && hidProductString.Contains("gamesir", StringComparison.OrdinalIgnoreCase)
            && !hidProductString.Contains("xbox", StringComparison.OrdinalIgnoreCase))
        {
            return hidProductString.Trim();
        }

        return defaultName;
    }

    private static (GameSirBatteryReading? Reading, string? Error) QueryGameSirDevice(
        HidCollectionInfo col,
        GameSirProtocolKind protocol,
        CancellationToken ct)
    {
        IntPtr handle = CreateFileW(
            col.DevicePath,
            GenericRead | GenericWrite,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            FileFlagOverlapped,
            IntPtr.Zero);

        if (handle == InvalidHandleValue)
        {
            int err = Marshal.GetLastWin32Error();
            return (null, $"apertura HID fallita (Win32 error {err})");
        }

        using var writeEvent = new ManualResetEvent(false);
        using var readEvent = new ManualResetEvent(false);
        byte[] request = GameSirHidBatteryProtocol.BuildQueryReport(protocol, col.OutputReportByteLength);
        byte[] readBuf = new byte[Math.Max(65, col.InputReportByteLength)];

        var pinnedWrite = GCHandle.Alloc(request, GCHandleType.Pinned);
        var pinnedRead = GCHandle.Alloc(readBuf, GCHandleType.Pinned);
        bool writePending = false;
        bool readPending = false;

        var writeOv = new NativeOverlappedStruct
        {
            EventHandle = writeEvent.SafeWaitHandle.DangerousGetHandle()
        };
        var readOv = new NativeOverlappedStruct
        {
            EventHandle = readEvent.SafeWaitHandle.DangerousGetHandle()
        };

        try
        {
            // Flush stale input frames queued before our read-only battery query
            HidD_FlushQueue(handle);

            // 1. Send single read-only query report (overlapped with 500ms timeout)
            bool writeOk = WriteFile(
                handle,
                pinnedWrite.AddrOfPinnedObject(),
                (uint)request.Length,
                out _,
                ref writeOv);

            if (!writeOk)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ErrorIoPending)
                    return (null, $"WriteFile HID fallito (Win32 error {err})");

                writePending = true;
                uint waitWrite = WaitForSingleObject(writeEvent.SafeWaitHandle.DangerousGetHandle(), 500);
                if (waitWrite != WaitObject0)
                    return (null, "timeout invio query batteria GameSir");

                writePending = false;
                if (!GetOverlappedResult(handle, ref writeOv, out _, false))
                {
                    int ovErr = Marshal.GetLastWin32Error();
                    return (null, $"errore WriteFile overlapped (Win32 error {ovErr})");
                }
            }

            // 2. Read reply frames until a valid battery reply arrives or bounded timeout expires
            int timeoutMs = protocol is GameSirProtocolKind.Cyclone2 or GameSirProtocolKind.G7Pro ? 1200 : 900;
            var sw = Stopwatch.StartNew();

            while (!ct.IsCancellationRequested && sw.ElapsedMilliseconds < timeoutMs)
            {
                if (!readPending)
                {
                    readEvent.Reset();
                    readOv.InternalLow = IntPtr.Zero;
                    readOv.InternalHigh = IntPtr.Zero;
                    readOv.OffsetLow = 0;
                    readOv.OffsetHigh = 0;
                    readOv.EventHandle = readEvent.SafeWaitHandle.DangerousGetHandle();

                    bool readOk = ReadFile(
                        handle,
                        pinnedRead.AddrOfPinnedObject(),
                        (uint)readBuf.Length,
                        out uint immediateBytes,
                        ref readOv);

                    if (readOk)
                    {
                        if (immediateBytes > 0)
                        {
                            var parsed = GameSirHidBatteryProtocol.TryParseReply(
                                protocol,
                                readBuf.AsSpan(0, (int)immediateBytes));
                            if (parsed is not null)
                                return (parsed, null);
                        }
                        continue;
                    }

                    int err = Marshal.GetLastWin32Error();
                    if (err != ErrorIoPending)
                        return (null, $"ReadFile HID fallito (Win32 error {err})");

                    readPending = true;
                }

                int remainingMs = (int)Math.Max(1, timeoutMs - sw.ElapsedMilliseconds);
                uint sliceMs = (uint)Math.Min(remainingMs, 200);
                uint waitRead = WaitForSingleObject(readEvent.SafeWaitHandle.DangerousGetHandle(), sliceMs);
                if (waitRead == WaitObject0)
                {
                    readPending = false;
                    if (!GetOverlappedResult(handle, ref readOv, out uint bytesRead, false))
                    {
                        int ovErr = Marshal.GetLastWin32Error();
                        return (null, $"errore ReadFile overlapped (Win32 error {ovErr})");
                    }

                    if (bytesRead > 0)
                    {
                        var parsed = GameSirHidBatteryProtocol.TryParseReply(
                            protocol,
                            readBuf.AsSpan(0, (int)bytesRead));
                        if (parsed is not null)
                            return (parsed, null);
                    }
                }
                else if (waitRead != WaitTimeout)
                {
                    break;
                }
            }

            return (null, "nessuna risposta batteria valida entro il timeout");
        }
        finally
        {
            if (writePending || readPending)
            {
                CancelIoEx(handle, IntPtr.Zero);
                if (writePending)
                    GetOverlappedResult(handle, ref writeOv, out _, true);
                if (readPending)
                    GetOverlappedResult(handle, ref readOv, out _, true);
            }

            if (pinnedRead.IsAllocated)
                pinnedRead.Free();
            if (pinnedWrite.IsAllocated)
                pinnedWrite.Free();

            CloseHandle(handle);
        }
    }

    #endregion

    #region Passive Overlapped Xenta Listener Session

    private sealed class XentaListenerSession : IDisposable
    {
        private readonly HidCollectionInfo _col;
        private readonly Action? _onPushUpdate;
        private readonly ManualResetEvent _stopEvent = new(false);
        private CancellationTokenSource? _cts;
        private Task? _task;
        private volatile bool _isRunning;
        private volatile string? _lastError;
        private bool _disposed;

        public XentaDeviceTracker Tracker { get; } = new();
        public bool IsRunning => _isRunning;
        public string? LastError => _lastError;

        public XentaListenerSession(HidCollectionInfo col, Action? onPushUpdate)
        {
            _col = col;
            _onPushUpdate = onPushUpdate;
        }

        public void Start()
        {
            if (_disposed || _isRunning)
                return;

            _cts = new CancellationTokenSource();
            _isRunning = true;
            _task = Task.Run(() => ReadLoop(_cts.Token));
        }

        private void ReadLoop(CancellationToken ct)
        {
            IntPtr hDevice = CreateFileW(
                _col.DevicePath,
                GenericRead,
                FileShareRead | FileShareWrite,
                IntPtr.Zero,
                OpenExisting,
                FileFlagOverlapped,
                IntPtr.Zero);

            if (hDevice == InvalidHandleValue)
            {
                int err = Marshal.GetLastWin32Error();
                _lastError = $"apertura passiva HID fallita (Win32 error {err})";
                _isRunning = false;
                return;
            }

            _lastError = null;
            using var readEvent = new ManualResetEvent(false);
            int bufLen = Math.Max(5, _col.InputReportByteLength);
            byte[] buffer = new byte[bufLen];
            var pinnedBuf = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            bool readPending = false;
            var overlapped = new NativeOverlappedStruct
            {
                EventHandle = readEvent.SafeWaitHandle.DangerousGetHandle()
            };

            IntPtr[] waitHandles =
            [
                readEvent.SafeWaitHandle.DangerousGetHandle(),
                _stopEvent.SafeWaitHandle.DangerousGetHandle()
            ];

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    if (!readPending)
                    {
                        readEvent.Reset();
                        overlapped.InternalLow = IntPtr.Zero;
                        overlapped.InternalHigh = IntPtr.Zero;
                        overlapped.OffsetLow = 0;
                        overlapped.OffsetHigh = 0;
                        overlapped.EventHandle = readEvent.SafeWaitHandle.DangerousGetHandle();

                        bool ok = ReadFile(
                            hDevice,
                            pinnedBuf.AddrOfPinnedObject(),
                            (uint)bufLen,
                            out uint immediateBytes,
                            ref overlapped);

                        if (ok)
                        {
                            if (immediateBytes >= 5 && Tracker.FeedReport(buffer.AsSpan(0, (int)immediateBytes), DateTime.UtcNow))
                                _onPushUpdate?.Invoke();
                            continue;
                        }

                        int err = Marshal.GetLastWin32Error();
                        if (err != ErrorIoPending)
                        {
                            if (err is not (ErrorDeviceNotConnected or ErrorOperationAborted))
                                _lastError = $"lettura HID interrotta (Win32 error {err})";
                            break;
                        }

                        readPending = true;
                    }

                    uint waitResult = WaitForMultipleObjects((uint)waitHandles.Length, waitHandles, false, 5000);
                    if (waitResult == WaitObject0)
                    {
                        readPending = false;
                        if (!GetOverlappedResult(hDevice, ref overlapped, out uint bytesRead, false))
                        {
                            int err = Marshal.GetLastWin32Error();
                            if (err is not (ErrorDeviceNotConnected or ErrorOperationAborted))
                                _lastError = $"errore I/O HID (Win32 error {err})";
                            break;
                        }

                        if (bytesRead >= 5 && Tracker.FeedReport(buffer.AsSpan(0, (int)bytesRead), DateTime.UtcNow))
                            _onPushUpdate?.Invoke();
                    }
                    else if (waitResult == WaitTimeout)
                    {
                        if (Tracker.EvaluateTimeout(DateTime.UtcNow))
                            _onPushUpdate?.Invoke();
                    }
                    else
                    {
                        // Stop signaled or wait failed
                        break;
                    }
                }
            }
            finally
            {
                if (readPending)
                {
                    CancelIoEx(hDevice, IntPtr.Zero);
                    // Wait briefly for kernel to release pinned buffer before freeing
                    GetOverlappedResult(hDevice, ref overlapped, out _, true);
                }

                if (pinnedBuf.IsAllocated)
                    pinnedBuf.Free();

                CloseHandle(hDevice);
                _isRunning = false;
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            try { _cts?.Cancel(); } catch { /* ignore */ }
            try { _stopEvent.Set(); } catch { /* ignore */ }
            try { _task?.Wait(TimeSpan.FromMilliseconds(500)); } catch { /* ignore */ }
            try { _cts?.Dispose(); } catch { /* ignore */ }
            try { _stopEvent.Dispose(); } catch { /* ignore */ }
        }
    }

    #endregion

    #region Native Win32 HID Enumeration (setupapi.dll + hid.dll + kernel32.dll)

    private sealed record HidCollectionInfo(
        string DevicePath,
        ushort VendorId,
        ushort ProductId,
        int InterfaceNumber,
        ushort UsagePage,
        ushort Usage,
        int InputReportByteLength,
        int OutputReportByteLength,
        int FeatureReportByteLength,
        string? ProductName,
        string? ManufacturerName);

    private static List<HidCollectionInfo> EnumerateSupportedHidCollections()
    {
        var results = new List<HidCollectionInfo>();
        HidD_GetHidGuid(out Guid hidGuid);

        IntPtr devInfoSet = SetupDiGetClassDevsW(
            ref hidGuid,
            null,
            IntPtr.Zero,
            DigcfPresent | DigcfDeviceInterface);

        if (devInfoSet == IntPtr.Zero || devInfoSet == InvalidHandleValue)
            return results;

        try
        {
            var ifaceData = new SpDeviceInterfaceData
            {
                CbSize = (uint)Marshal.SizeOf<SpDeviceInterfaceData>()
            };

            for (uint i = 0; SetupDiEnumDeviceInterfaces(devInfoSet, IntPtr.Zero, ref hidGuid, i, ref ifaceData); i++)
            {
                string? path = GetDeviceInterfacePath(devInfoSet, ref ifaceData);
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                // Fast path filter: never open handles for unrelated HID devices
                if (!TryParseVidPidFromHidPath(path, out ushort pathVid, out ushort pathPid))
                    continue;
                if (!IsSupportedHidVidPid(pathVid, pathPid))
                    continue;

                var info = InspectHidCollection(path, pathVid, pathPid);
                if (info is not null)
                    results.Add(info);
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfoSet);
        }

        return results;
    }

    private static string? GetDeviceInterfacePath(IntPtr devInfoSet, ref SpDeviceInterfaceData ifaceData)
    {
        SetupDiGetDeviceInterfaceDetailW(devInfoSet, ref ifaceData, IntPtr.Zero, 0, out uint reqSize, IntPtr.Zero);
        if (reqSize <= 4 || reqSize > 16384)
            return null;

        IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
        try
        {
            // SP_DEVICE_INTERFACE_DETAIL_DATA_W.cbSize is 8 on 64-bit Windows, 6 on 32-bit
            int cbSize = IntPtr.Size == 8 ? 8 : 6;
            Marshal.WriteInt32(detailBuf, 0, cbSize);

            if (!SetupDiGetDeviceInterfaceDetailW(devInfoSet, ref ifaceData, detailBuf, reqSize, out _, IntPtr.Zero))
                return null;

            return Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4));
        }
        finally
        {
            Marshal.FreeHGlobal(detailBuf);
        }
    }

    private static HidCollectionInfo? InspectHidCollection(string path, ushort fallbackVid, ushort fallbackPid)
    {
        IntPtr handle = CreateFileW(
            path,
            0, // Metadata-only access succeeds even on protected HID collections
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            0,
            IntPtr.Zero);

        if (handle == InvalidHandleValue)
            return null;

        try
        {
            ushort vid = fallbackVid;
            ushort pid = fallbackPid;

            var attrs = new HiddAttributes { Size = (uint)Marshal.SizeOf<HiddAttributes>() };
            if (HidD_GetAttributes(handle, ref attrs))
            {
                vid = attrs.VendorID;
                pid = attrs.ProductID;
            }

            if (!IsSupportedHidVidPid(vid, pid))
                return null;

            ushort usagePage = 0;
            ushort usage = 0;
            int inputLen = 0;
            int outputLen = 0;
            int featureLen = 0;

            if (HidD_GetPreparsedData(handle, out IntPtr preparsed) && preparsed != IntPtr.Zero)
            {
                try
                {
                    if (HidP_GetCaps(preparsed, out HidpCaps caps) == HidpStatusSuccess)
                    {
                        usagePage = caps.UsagePage;
                        usage = caps.Usage;
                        inputLen = caps.InputReportByteLength;
                        outputLen = caps.OutputReportByteLength;
                        featureLen = caps.FeatureReportByteLength;
                    }
                }
                finally
                {
                    HidD_FreePreparsedData(preparsed);
                }
            }

            string? product = ReadHidString(handle, isManufacturer: false);
            string? manufacturer = ReadHidString(handle, isManufacturer: true);

            return new HidCollectionInfo(
                DevicePath: path,
                VendorId: vid,
                ProductId: pid,
                InterfaceNumber: ExtractInterfaceNumber(path),
                UsagePage: usagePage,
                Usage: usage,
                InputReportByteLength: inputLen,
                OutputReportByteLength: outputLen,
                FeatureReportByteLength: featureLen,
                ProductName: product,
                ManufacturerName: manufacturer);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static string? ReadHidString(IntPtr handle, bool isManufacturer)
    {
        var buf = new byte[256];
        bool ok = isManufacturer
            ? HidD_GetManufacturerString(handle, buf, (uint)buf.Length)
            : HidD_GetProductString(handle, buf, (uint)buf.Length);

        if (!ok)
            return null;

        string s = Encoding.Unicode.GetString(buf);
        int nul = s.IndexOf('\0');
        string trimmed = (nul >= 0 ? s[..nul] : s).Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    private static readonly IntPtr InvalidHandleValue = new(-1);
    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceInterface = 0x00000010;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;
    private const int ErrorIoPending = 997;
    private const int ErrorOperationAborted = 995;
    private const int ErrorDeviceNotConnected = 1167;
    private const uint WaitObject0 = 0x00000000;
    private const uint WaitTimeout = 0x00000102;
    private const int HidpStatusSuccess = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public uint CbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HiddAttributes
    {
        public uint Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidpCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeOverlappedStruct
    {
        public IntPtr InternalLow;
        public IntPtr InternalHigh;
        public uint OffsetLow;
        public uint OffsetHigh;
        public IntPtr EventHandle;
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetAttributes(IntPtr hidDeviceObject, ref HiddAttributes attributes);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetPreparsedData(IntPtr hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HidpCaps capabilities);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetProductString(IntPtr hidDeviceObject, byte[] buffer, uint bufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetManufacturerString(IntPtr hidDeviceObject, byte[] buffer, uint bufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_SetFeature(IntPtr hidDeviceObject, byte[] reportBuffer, uint reportBufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetFeature(IntPtr hidDeviceObject, byte[] reportBuffer, uint reportBufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_FlushQueue(IntPtr hidDeviceObject);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevsW(
        ref Guid classGuid,
        string? enumerator,
        IntPtr hwndParent,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet,
        IntPtr deviceInfoData,
        ref Guid interfaceClassGuid,
        uint memberIndex,
        ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize,
        out uint requiredSize,
        IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(
        IntPtr hFile,
        IntPtr lpBuffer,
        uint nNumberOfBytesToRead,
        out uint lpNumberOfBytesRead,
        ref NativeOverlappedStruct lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteFile(
        IntPtr hFile,
        IntPtr lpBuffer,
        uint nNumberOfBytesToWrite,
        out uint lpNumberOfBytesWritten,
        ref NativeOverlappedStruct lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOverlappedResult(
        IntPtr hFile,
        ref NativeOverlappedStruct lpOverlapped,
        out uint lpNumberOfBytesTransferred,
        [MarshalAs(UnmanagedType.Bool)] bool bWait);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(IntPtr hFile, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForMultipleObjects(
        uint nCount,
        IntPtr[] lpHandles,
        [MarshalAs(UnmanagedType.Bool)] bool bWaitAll,
        uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    #endregion

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        StopListeners();
    }
}
