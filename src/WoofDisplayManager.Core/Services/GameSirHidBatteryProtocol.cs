namespace WoofDisplayManager.Core.Services;

public enum GameSirProtocolKind
{
    None = 0,
    Nova = 1,
    NovaBit7 = 2,
    Cyclone2 = 3,
    G7Pro = 4,
    Cyclone3 = 5,
    Sapjoy = 6
}

public sealed record GameSirModelDefinition(
    ushort ProductId,
    string DefaultName,
    string StableSlotKey,
    GameSirProtocolKind Protocol,
    bool IsUsbCable);

public sealed record GameSirBatteryReading(
    int? BatteryPercent,
    bool IsCharging,
    string? DeviceIdentity = null);

/// <summary>
/// Pure, read-only USB-HID battery protocol definitions, request builders, and reply parsers
/// for GameSir 2.4 GHz &amp; wired controllers (VID 0x3537: Nova / Nova 2 Lite, Nova Vision, T3XS,
/// Cyclone 2, Cyclone 3 / N3S, G7 Pro / 8K, Nova Pro / Tarantula Pro).
/// Zero settings, remapping, lighting, or firmware writes are ever sent.
/// </summary>
public static class GameSirHidBatteryProtocol
{
    public const ushort VendorId = 0x3537;
    public const ushort IdleNovaDonglePid = 0x2106; // "Zikway HID zk" — Nova 2.4G dongle with no pad linked

    public const ushort NovaUsagePage = 0xFF7A;
    public const ushort Cyclone2UsagePage = 0xFFF0;
    public const ushort Cyclone2Usage = 0x0040;
    public const ushort SapjoyUsagePage = 0xFFA0;

    private static readonly Dictionary<ushort, GameSirModelDefinition> Models = new()
    {
        // Nova / Nova 2 Lite family (all share stable slot "gamesir:3537:nova" across idle dongle 2106 / wireless / cable)
        [0x1098] = new(0x1098, "GameSir Nova", "gamesir:3537:nova", GameSirProtocolKind.Nova, IsUsbCable: false),
        [0x1040] = new(0x1040, "GameSir Nova Lite", "gamesir:3537:nova", GameSirProtocolKind.Nova, IsUsbCable: false),
        [0x100F] = new(0x100F, "GameSir Nova", "gamesir:3537:nova", GameSirProtocolKind.Nova, IsUsbCable: true),

        // Nova Vision & T3XS (bit 7 of byte 18 = charging, low 7 bits = percent)
        [0x10BD] = new(0x10BD, "GameSir Nova Vision", "gamesir:3537:nova-vision", GameSirProtocolKind.NovaBit7, IsUsbCable: false),
        [0x1141] = new(0x1141, "GameSir Nova Vision", "gamesir:3537:nova-vision", GameSirProtocolKind.NovaBit7, IsUsbCable: true),
        [0x10BE] = new(0x10BE, "GameSir T3XS", "gamesir:3537:t3xs", GameSirProtocolKind.NovaBit7, IsUsbCable: false),
        [0x105A] = new(0x105A, "GameSir T3XS", "gamesir:3537:t3xs", GameSirProtocolKind.NovaBit7, IsUsbCable: true),

        // Cyclone 3 & N3S
        [0x10ED] = new(0x10ED, "GameSir Cyclone 3", "gamesir:3537:cyclone3", GameSirProtocolKind.Cyclone3, IsUsbCable: false),
        [0x10EF] = new(0x10EF, "GameSir Cyclone 3", "gamesir:3537:cyclone3", GameSirProtocolKind.Cyclone3, IsUsbCable: true),
        [0x10E8] = new(0x10E8, "GameSir N3S", "gamesir:3537:n3s", GameSirProtocolKind.Cyclone3, IsUsbCable: false),
        [0x10E9] = new(0x10E9, "GameSir N3S", "gamesir:3537:n3s", GameSirProtocolKind.Cyclone3, IsUsbCable: true),

        // Cyclone 2
        [0x100B] = new(0x100B, "GameSir Cyclone 2", "gamesir:3537:cyclone2", GameSirProtocolKind.Cyclone2, IsUsbCable: false),

        // G7 Pro / G7 Pro 8K editions
        [0x1022] = new(0x1022, "GameSir G7 Pro", "gamesir:3537:g7pro", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x6700] = new(0x6700, "GameSir G7 Pro", "gamesir:3537:g7pro", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x6701] = new(0x6701, "GameSir G7 Pro", "gamesir:3537:g7pro", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x10C5] = new(0x10C5, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: true),
        [0x10C6] = new(0x10C6, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x10B7] = new(0x10B7, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x10B8] = new(0x10B8, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x10B9] = new(0x10B9, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x10C7] = new(0x10C7, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x10C8] = new(0x10C8, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x10C9] = new(0x10C9, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x10CA] = new(0x10CA, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x10CB] = new(0x10CB, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x10CC] = new(0x10CC, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x10CD] = new(0x10CD, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: false),
        [0x10CE] = new(0x10CE, "GameSir G7 Pro 8K", "gamesir:3537:g7pro8k", GameSirProtocolKind.G7Pro, IsUsbCable: false),

        // Nova Pro / Tarantula Pro (SAPJoy)
        [0x100E] = new(0x100E, "GameSir Nova Pro", "gamesir:3537:sapjoy", GameSirProtocolKind.Sapjoy, IsUsbCable: true),
        [0x103E] = new(0x103E, "GameSir Controller", "gamesir:3537:sapjoy", GameSirProtocolKind.Sapjoy, IsUsbCable: false),
        [0x1050] = new(0x1050, "GameSir Tarantula Pro", "gamesir:3537:tarantula", GameSirProtocolKind.Sapjoy, IsUsbCable: false),
    };

    public static bool IsSupportedVidPid(ushort vid, ushort pid)
    {
        if (vid != VendorId)
            return false;

        return pid == IdleNovaDonglePid || Models.ContainsKey(pid);
    }

    public static GameSirModelDefinition? GetModel(ushort pid) =>
        Models.TryGetValue(pid, out var def) ? def : null;

    public static bool MatchesCollection(GameSirProtocolKind protocol, ushort usagePage, ushort usage, int inputLen, int outputLen)
    {
        return protocol switch
        {
            GameSirProtocolKind.Nova or GameSirProtocolKind.NovaBit7 =>
                usagePage == NovaUsagePage && outputLen >= 3 && inputLen >= 19,
            GameSirProtocolKind.Cyclone3 =>
                usagePage == NovaUsagePage && outputLen >= 6 && inputLen >= 36,
            GameSirProtocolKind.Cyclone2 or GameSirProtocolKind.G7Pro =>
                usagePage == Cyclone2UsagePage && usage == Cyclone2Usage && outputLen >= 3 && inputLen >= 37,
            GameSirProtocolKind.Sapjoy =>
                usagePage == SapjoyUsagePage && outputLen >= 4 && inputLen >= 15,
            _ => false
        };
    }

    public static byte[] BuildQueryReport(GameSirProtocolKind protocol, int outputReportByteLength)
    {
        int len = Math.Clamp(outputReportByteLength, 8, 512);
        var buf = new byte[len];

        switch (protocol)
        {
            case GameSirProtocolKind.Nova:
            case GameSirProtocolKind.NovaBit7:
                // Report ID 0x00 + read-only DeviceInfo command [0x01, 0x01]
                buf[0] = 0x00;
                buf[1] = 0x01;
                buf[2] = 0x01;
                break;

            case GameSirProtocolKind.Cyclone3:
                // Report ID 0x00 + BaseInfo command [0x20, 0x00, 0x04, 0x24]
                buf[0] = 0x00;
                buf[1] = 0x20;
                buf[2] = 0x00;
                buf[3] = 0x04;
                buf[4] = 0x24;
                break;

            case GameSirProtocolKind.Cyclone2:
                // Report ID 0x0F + sub-command 0x03 (read-only state stream request)
                buf[0] = 0x0F;
                buf[1] = 0x03;
                break;

            case GameSirProtocolKind.G7Pro:
                // Report ID 0x0F + sub-command 0xF2 (read-only state query)
                buf[0] = 0x0F;
                buf[1] = 0xF2;
                break;

            case GameSirProtocolKind.Sapjoy:
                // Report ID 0x07 + SAPJoy GetDeviceInfo [0x03, 0x0A, 0x01]
                buf[0] = 0x07;
                buf[1] = 0x03;
                buf[2] = 0x0A;
                buf[3] = 0x01;
                break;
        }

        return buf;
    }

    /// <summary>
    /// Strips leading Win32 Report ID 0x00 when the HID collection uses unnumbered reports,
    /// preserving numbered Report IDs (0x06, 0x12, etc.).
    /// </summary>
    public static ReadOnlySpan<byte> NormalizeInputFrame(ReadOnlySpan<byte> rawReport)
    {
        if (rawReport.Length > 1 && rawReport[0] == 0x00)
            return rawReport.Slice(1);

        return rawReport;
    }

    public static GameSirBatteryReading? TryParseReply(GameSirProtocolKind protocol, ReadOnlySpan<byte> rawReport)
    {
        var frame = NormalizeInputFrame(rawReport);

        return protocol switch
        {
            GameSirProtocolKind.Nova => TryParseNova(frame, bit7Charging: false),
            GameSirProtocolKind.NovaBit7 => TryParseNova(frame, bit7Charging: true),
            GameSirProtocolKind.Cyclone3 => TryParseCyclone3(frame),
            GameSirProtocolKind.Cyclone2 => TryParseCyclone2(frame, isG7Pro: false),
            GameSirProtocolKind.G7Pro => TryParseCyclone2(frame, isG7Pro: true),
            GameSirProtocolKind.Sapjoy => TryParseSapjoy(frame),
            _ => null
        };
    }

    private static GameSirBatteryReading? TryParseNova(ReadOnlySpan<byte> frame, bool bit7Charging)
    {
        // Unsolicited F4 00 ... frames arrive on the same collection and are ignored
        if (frame.Length < 19 || frame[0] != 0x01)
            return null;

        byte value = frame[18];
        if (bit7Charging)
        {
            int level = value & 0x7F;
            if (level > 100)
                return null;
            return new GameSirBatteryReading(level, (value & 0x80) != 0);
        }

        if (value == 0xFF)
            return new GameSirBatteryReading(null, IsCharging: true);

        return value <= 100 ? new GameSirBatteryReading(value, IsCharging: false) : null;
    }

    private static GameSirBatteryReading? TryParseCyclone3(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 35 || frame[0] != 0x20 || frame[1] != 0x00 || frame[2] != 0x23 || frame[21] > 100)
            return null;

        return new GameSirBatteryReading(frame[21], frame[22] == 1);
    }

    private static GameSirBatteryReading? TryParseCyclone2(ReadOnlySpan<byte> frame, bool isG7Pro)
    {
        if (frame.Length < 37 || frame[0] != 0x12 || frame[36] > 100)
            return null;

        // Unpaired G7 Pro receiver streams report 0x12 followed by all zeros
        if (isG7Pro)
        {
            bool anyNonZero = false;
            for (int i = 1; i < frame.Length; i++)
            {
                if (frame[i] != 0)
                {
                    anyNonZero = true;
                    break;
                }
            }
            if (!anyNonZero)
                return null;
        }

        bool charging = isG7Pro ? (frame[35] & 1) != 0 : frame[35] == 1;
        return new GameSirBatteryReading(frame[36], charging);
    }

    private static GameSirBatteryReading? TryParseSapjoy(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 15 || frame[0] != 0x06 || frame[2] != 0x0A || frame[3] != 0x01)
            return null;

        if (frame[1] < 14 || frame[1] + 1 > frame.Length)
            return null;

        byte battery = frame[13];
        if (battery > 100 && battery != 0xFF)
            return null;

        string? identity = null;
        var addr = frame.Slice(7, 6);
        bool allZero = true;
        bool allFf = true;
        for (int i = 0; i < addr.Length; i++)
        {
            if (addr[i] != 0x00) allZero = false;
            if (addr[i] != 0xFF) allFf = false;
        }
        if (!allZero && !allFf)
            identity = "sapjoy:" + Convert.ToHexString(addr);

        return battery == 0xFF
            ? new GameSirBatteryReading(null, IsCharging: true, DeviceIdentity: identity)
            : new GameSirBatteryReading(battery, IsCharging: false, DeviceIdentity: identity);
    }
}
