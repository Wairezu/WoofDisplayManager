using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace WoofDisplayManager.Core.Argb;

public readonly record struct Rgb24(byte R, byte G, byte B)
{
    public static Rgb24 Black => new(0, 0, 0);

    public Rgb24 WithBrightness(int brightnessPercent)
    {
        int scale = Math.Clamp(brightnessPercent, 0, 100);
        if (scale >= 100) return this;
        if (scale <= 0) return Black;
        return new Rgb24(
            (byte)(R * scale / 100),
            (byte)(G * scale / 100),
            (byte)(B * scale / 100));
    }

    public static Rgb24 Lerp(Rgb24 a, Rgb24 b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new Rgb24(
            (byte)Math.Clamp(a.R + (b.R - a.R) * t, 0, 255),
            (byte)Math.Clamp(a.G + (b.G - a.G) * t, 0, 255),
            (byte)Math.Clamp(a.B + (b.B - a.B) * t, 0, 255));
    }

    public static Rgb24 FromHex(string? hex, Rgb24 fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return fallback;

        var s = hex.Trim().TrimStart('#');
        if (s.Length == 3
            && byte.TryParse($"{s[0]}{s[0]}", System.Globalization.NumberStyles.HexNumber, null, out byte r3)
            && byte.TryParse($"{s[1]}{s[1]}", System.Globalization.NumberStyles.HexNumber, null, out byte g3)
            && byte.TryParse($"{s[2]}{s[2]}", System.Globalization.NumberStyles.HexNumber, null, out byte b3))
        {
            return new Rgb24(r3, g3, b3);
        }

        if (s.Length == 8)
            s = s[2..8]; // Strip leading alpha byte (#AARRGGBB -> RRGGBB)

        if (s.Length == 6
            && byte.TryParse(s[0..2], System.Globalization.NumberStyles.HexNumber, null, out byte r)
            && byte.TryParse(s[2..4], System.Globalization.NumberStyles.HexNumber, null, out byte g)
            && byte.TryParse(s[4..6], System.Globalization.NumberStyles.HexNumber, null, out byte b))
        {
            return new Rgb24(r, g, b);
        }

        return fallback;
    }

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
}

public sealed record OpenRgbZoneCandidate(int ZoneIndex, int LedsMax);

public sealed record OpenRgbDeviceInfo(
    int DeviceIndex,
    string Name,
    string DeviceType,
    int LedCount,
    int DirectModeIndex,
    int ActiveModeIndex = -1,
    string ActiveModeName = "Unknown",
    byte[]? DirectModeRawBytes = null,
    int ZoneCount = 0,
    IReadOnlyList<OpenRgbZoneCandidate>? UnconfiguredZones = null
)
{
    public bool IsDirectModeActive =>
        (DirectModeIndex >= 0 && ActiveModeIndex == DirectModeIndex)
        || ActiveModeName.Equals("Direct", StringComparison.OrdinalIgnoreCase);

    public string IndexedDisplayName => $"[#{DeviceIndex}] {Name}";

    public string CompactStatusBadge => $"{LedCount} LED • {(IsDirectModeActive ? "Direct" : ActiveModeName)}";

    public string DetailedTooltip => $"[#{DeviceIndex}] {Name} ({DeviceType}) — {LedCount} LED, {ZoneCount} Zone — {ActiveModeName}";
}

public interface IOpenRgbClient : IDisposable
{
    bool IsConnected { get; }
    uint NegotiatedProtocolVersion { get; }
    Task<IReadOnlyList<OpenRgbDeviceInfo>> ConnectAsync(string host, int port, CancellationToken ct = default);
    Task<int> RequestControllerCountAsync(CancellationToken ct = default);
    Task<IReadOnlyList<OpenRgbDeviceInfo>> RefreshControllersAsync(bool forceDirectOnAll = true, CancellationToken ct = default);
    Task<OpenRgbDeviceInfo> EnsureDirectModeAsync(OpenRgbDeviceInfo device, bool forceSend = false, CancellationToken ct = default);
    Task<bool> ResizeZoneAsync(int deviceIndex, int zoneIndex, int newSize, CancellationToken ct = default);
    Task<bool> UpdateDeviceLedsAsync(int deviceIndex, ReadOnlyMemory<Rgb24> colors, CancellationToken ct = default);
    void Disconnect();
}

/// <summary>
/// Lightweight, zero-dependency OpenRGB SDK binary TCP client (explicitly negotiates Protocol v3,
/// with parser support for v0..v5, default 127.0.0.1:6742).
/// Automatically activates Direct mode via NET_PACKET_ID_RGBCONTROLLER_SETCUSTOMMODE (1100, empty payload)
/// and NET_PACKET_ID_RGBCONTROLLER_UPDATEMODE (1101), resizes unconfigured 0-LED addressable zones via
/// NET_PACKET_ID_RGBCONTROLLER_RESIZEZONE (1000), and supports live controller re-enumeration after boot.
/// </summary>
public sealed class OpenRgbSdkClient : IOpenRgbClient
{
    public const int HeaderSize = 16;
    public const uint PacketRequestControllerCount = 0;
    public const uint PacketRequestControllerData = 1;
    public const uint PacketRequestProtocolVersion = 40;
    public const uint PacketSetClientName = 50;
    public const uint PacketDeviceListUpdated = 100;
    public const uint PacketResizeZone = 1000;
    public const uint PacketUpdateLeds = 1050;
    public const uint PacketSetCustomMode = 1100;
    public const uint PacketUpdateMode = 1101;
    public const uint PacketSaveMode = 1102;
    public const uint SupportedProtocolVersion = 3;
    public const int DefaultUnconfiguredZoneSize = 40;

    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private TcpClient? _tcpClient;
    private NetworkStream? _stream;
    private uint _negotiatedVersion;
    private byte[] _sendBuffer = new byte[4096];
    private bool _disposed;

    public bool IsConnected => _tcpClient is { Connected: true } && _stream is not null;
    public uint NegotiatedProtocolVersion => _negotiatedVersion;

    public static void WriteHeader(Span<byte> header, uint deviceIndex, uint packetId, uint payloadSize)
    {
        header[0] = (byte)'O';
        header[1] = (byte)'R';
        header[2] = (byte)'G';
        header[3] = (byte)'B';
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..8], deviceIndex);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..12], packetId);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..16], payloadSize);
    }

    /// <summary>
    /// Builds a binary NET_PACKET_ID_RGBCONTROLLER_SETCUSTOMMODE (1100) packet with empty payload (16 bytes total).
    /// </summary>
    public static int BuildSetCustomModePacket(Span<byte> packetBuffer, uint deviceIndex)
    {
        if (packetBuffer.Length < HeaderSize)
            throw new ArgumentException("Packet buffer too small for SetCustomMode header.", nameof(packetBuffer));

        WriteHeader(packetBuffer[..HeaderSize], deviceIndex, PacketSetCustomMode, payloadSize: 0);
        return HeaderSize;
    }

    /// <summary>
    /// Builds a binary NET_PACKET_ID_RGBCONTROLLER_RESIZEZONE (1000) packet (16-byte header + int32 zoneIdx + int32 newSize).
    /// </summary>
    public static int BuildResizeZonePacket(Span<byte> packetBuffer, uint deviceIndex, int zoneIndex, int newSize)
    {
        const int payloadSize = 8;
        const int totalSize = HeaderSize + payloadSize;
        if (packetBuffer.Length < totalSize)
            throw new ArgumentException("Packet buffer too small for ResizeZone payload.", nameof(packetBuffer));

        WriteHeader(packetBuffer[..HeaderSize], deviceIndex, PacketResizeZone, payloadSize);
        BinaryPrimitives.WriteInt32LittleEndian(packetBuffer.Slice(HeaderSize, 4), zoneIndex);
        BinaryPrimitives.WriteInt32LittleEndian(packetBuffer.Slice(HeaderSize + 4, 4), newSize);
        return totalSize;
    }

    public static int BuildUpdateLedsPacket(Span<byte> packetBuffer, uint deviceIndex, ReadOnlySpan<Rgb24> colors)
    {
        int payloadSize = 4 + 2 + colors.Length * 4;
        int totalSize = HeaderSize + payloadSize;
        if (packetBuffer.Length < totalSize)
            throw new ArgumentException("Packet buffer too small for LED update payload.", nameof(packetBuffer));

        WriteHeader(packetBuffer[..HeaderSize], deviceIndex, PacketUpdateLeds, (uint)payloadSize);
        var payload = packetBuffer[HeaderSize..totalSize];
        BinaryPrimitives.WriteUInt32LittleEndian(payload[0..4], (uint)payloadSize);
        BinaryPrimitives.WriteUInt16LittleEndian(payload[4..6], (ushort)colors.Length);

        int offset = 6;
        for (int i = 0; i < colors.Length; i++)
        {
            payload[offset] = colors[i].R;
            payload[offset + 1] = colors[i].G;
            payload[offset + 2] = colors[i].B;
            payload[offset + 3] = 0;
            offset += 4;
        }

        return totalSize;
    }

    /// <summary>
    /// Builds a binary NET_PACKET_ID_RGBCONTROLLER_UPDATEMODE (1101) packet using the exact
    /// serialized mode payload captured from RequestControllerData for the negotiated protocol version.
    /// </summary>
    public static int BuildUpdateModePacket(
        Span<byte> packetBuffer,
        uint deviceIndex,
        int modeIndex,
        ReadOnlySpan<byte> serializedModeData)
    {
        int payloadSize = 4 + 4 + serializedModeData.Length;
        int totalSize = HeaderSize + payloadSize;
        if (packetBuffer.Length < totalSize)
            throw new ArgumentException("Packet buffer too small for UpdateMode payload.", nameof(packetBuffer));

        WriteHeader(packetBuffer[..HeaderSize], deviceIndex, PacketUpdateMode, (uint)payloadSize);
        var payload = packetBuffer[HeaderSize..totalSize];
        BinaryPrimitives.WriteUInt32LittleEndian(payload[0..4], (uint)payloadSize);
        BinaryPrimitives.WriteInt32LittleEndian(payload[4..8], modeIndex);
        serializedModeData.CopyTo(payload[8..]);

        return totalSize;
    }

    public async Task<IReadOnlyList<OpenRgbDeviceInfo>> ConnectAsync(string host, int port, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            DisconnectUnlocked();

            var client = new TcpClient { NoDelay = true, ReceiveTimeout = 2500, SendTimeout = 2500 };
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(TimeSpan.FromSeconds(2));

            await client.ConnectAsync(host, port, connectCts.Token).ConfigureAwait(false);
            _tcpClient = client;
            _stream = client.GetStream();

            // 1. Explicitly negotiate protocol v3 (supported by all OpenRGB 0.7..1.0+ servers without v4/v5 complexity)
            byte[] verPayload = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(verPayload, SupportedProtocolVersion);
            await SendPacketUnlockedAsync(0, PacketRequestProtocolVersion, verPayload, ct).ConfigureAwait(false);
            var (_, _, verResp) = await ReadExpectedPacketUnlockedAsync(PacketRequestProtocolVersion, ct).ConfigureAwait(false);
            uint serverVer = verResp.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(verResp) : 0;
            _negotiatedVersion = Math.Min(serverVer, SupportedProtocolVersion);

            // 2. Register client name
            byte[] nameBytes = Encoding.UTF8.GetBytes("WoofDisplayHub\0");
            await SendPacketUnlockedAsync(0, PacketSetClientName, nameBytes, ct).ConfigureAwait(false);

            // 3. Query & activate all currently enumerated controllers
            return await EnumerateControllersUnlockedAsync(forceDirectOnAll: true, ct).ConfigureAwait(false);
        }
        catch
        {
            DisconnectUnlocked();
            throw;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<int> RequestControllerCountAsync(CancellationToken ct = default)
    {
        if (!IsConnected)
            return -1;

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_stream is null)
                return -1;

            await SendPacketUnlockedAsync(0, PacketRequestControllerCount, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);
            var (_, _, countResp) = await ReadExpectedPacketUnlockedAsync(PacketRequestControllerCount, ct).ConfigureAwait(false);
            return countResp.Length >= 4 ? (int)BinaryPrimitives.ReadUInt32LittleEndian(countResp) : 0;
        }
        catch
        {
            DisconnectUnlocked();
            return -1;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<IReadOnlyList<OpenRgbDeviceInfo>> RefreshControllersAsync(bool forceDirectOnAll = true, CancellationToken ct = default)
    {
        if (!IsConnected)
            return Array.Empty<OpenRgbDeviceInfo>();

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_stream is null)
                return Array.Empty<OpenRgbDeviceInfo>();

            return await EnumerateControllersUnlockedAsync(forceDirectOnAll, ct).ConfigureAwait(false);
        }
        catch
        {
            DisconnectUnlocked();
            return Array.Empty<OpenRgbDeviceInfo>();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task<IReadOnlyList<OpenRgbDeviceInfo>> EnumerateControllersUnlockedAsync(bool forceDirectOnAll, CancellationToken ct)
    {
        await SendPacketUnlockedAsync(0, PacketRequestControllerCount, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);
        var (_, _, countResp) = await ReadExpectedPacketUnlockedAsync(PacketRequestControllerCount, ct).ConfigureAwait(false);
        uint count = countResp.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(countResp) : 0;

        var devices = new List<OpenRgbDeviceInfo>((int)Math.Min(count, 64));
        byte[] protoArg = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(protoArg, _negotiatedVersion);

        for (uint i = 0; i < count && i < 64; i++)
        {
            var parsed = await FetchSingleControllerUnlockedAsync(i, protoArg, ct).ConfigureAwait(false);
            if (parsed is null)
                continue;

            // If an addressable zone came up with 0 LEDs after boot, resize it so the header becomes addressable
            if (parsed.UnconfiguredZones is { Count: > 0 } && _stream is not null)
            {
                bool resizedAny = false;
                foreach (var z in parsed.UnconfiguredZones)
                {
                    int targetSize = Math.Clamp(DefaultUnconfiguredZoneSize, 1, Math.Max(1, z.LedsMax));
                    int resizeLen = BuildResizeZonePacket(_sendBuffer, i, z.ZoneIndex, targetSize);
                    await _stream.WriteAsync(_sendBuffer.AsMemory(0, resizeLen), ct).ConfigureAwait(false);
                    resizedAny = true;
                }

                if (resizedAny)
                {
                    var refreshed = await FetchSingleControllerUnlockedAsync(i, protoArg, ct).ConfigureAwait(false);
                    if (refreshed is not null)
                        parsed = refreshed;
                }
            }

            var activated = await ActivateDirectModeUnlockedAsync(parsed, forceSend: forceDirectOnAll, ct).ConfigureAwait(false);
            devices.Add(activated);
        }

        return devices;
    }

    private async Task<OpenRgbDeviceInfo?> FetchSingleControllerUnlockedAsync(uint deviceIndex, byte[] protoArg, CancellationToken ct)
    {
        await SendPacketUnlockedAsync(
            deviceIndex,
            PacketRequestControllerData,
            _negotiatedVersion >= 1 ? protoArg : ReadOnlyMemory<byte>.Empty,
            ct).ConfigureAwait(false);

        var (_, _, data) = await ReadExpectedPacketUnlockedAsync(PacketRequestControllerData, ct).ConfigureAwait(false);
        return ParseControllerData((int)deviceIndex, data, _negotiatedVersion);
    }

    public async Task<bool> ResizeZoneAsync(int deviceIndex, int zoneIndex, int newSize, CancellationToken ct = default)
    {
        if (!IsConnected || newSize <= 0)
            return false;

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_stream is null)
                return false;

            int len = BuildResizeZonePacket(_sendBuffer, (uint)deviceIndex, zoneIndex, newSize);
            await _stream.WriteAsync(_sendBuffer.AsMemory(0, len), ct).ConfigureAwait(false);
            return true;
        }
        catch
        {
            DisconnectUnlocked();
            return false;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<OpenRgbDeviceInfo> EnsureDirectModeAsync(OpenRgbDeviceInfo device, bool forceSend = false, CancellationToken ct = default)
    {
        if (!IsConnected || (!forceSend && device.IsDirectModeActive))
            return device;

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_stream is null)
                return device;
            return await ActivateDirectModeUnlockedAsync(device, forceSend, ct).ConfigureAwait(false);
        }
        catch
        {
            DisconnectUnlocked();
            return device;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task<OpenRgbDeviceInfo> ActivateDirectModeUnlockedAsync(OpenRgbDeviceInfo dev, bool forceSend, CancellationToken ct)
    {
        if (_stream is null || (!forceSend && dev.IsDirectModeActive))
            return dev;

        // 1. Always send standard NET_PACKET_ID_RGBCONTROLLER_SETCUSTOMMODE (1100, empty payload)
        //    This is OpenRGB's canonical call to switch controllers (including ASUS Aura X670E) into Direct mode.
        int customLen = BuildSetCustomModePacket(_sendBuffer, (uint)dev.DeviceIndex);
        await _stream.WriteAsync(_sendBuffer.AsMemory(0, customLen), ct).ConfigureAwait(false);

        // 2. If the controller explicitly exposes a "Direct" mode entry, also send NET_PACKET_ID_RGBCONTROLLER_UPDATEMODE (1101)
        //    with the exact mode payload for the negotiated protocol version as reinforcement.
        if (dev.DirectModeIndex >= 0 && dev.DirectModeRawBytes is { Length: > 0 })
        {
            int needed = HeaderSize + 8 + dev.DirectModeRawBytes.Length;
            if (_sendBuffer.Length < needed)
                _sendBuffer = new byte[needed];

            int updateLen = BuildUpdateModePacket(_sendBuffer, (uint)dev.DeviceIndex, dev.DirectModeIndex, dev.DirectModeRawBytes);
            await _stream.WriteAsync(_sendBuffer.AsMemory(0, updateLen), ct).ConfigureAwait(false);
            return dev with { ActiveModeIndex = dev.DirectModeIndex, ActiveModeName = "Direct" };
        }

        return dev.DirectModeIndex >= 0
            ? dev with { ActiveModeIndex = dev.DirectModeIndex, ActiveModeName = "Direct" }
            : dev with { ActiveModeName = "Direct (Custom)" };
    }

    public async Task<bool> UpdateDeviceLedsAsync(int deviceIndex, ReadOnlyMemory<Rgb24> colors, CancellationToken ct = default)
    {
        if (!IsConnected || colors.Length == 0)
            return false;

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_stream is null)
                return false;

            int required = HeaderSize + 4 + 2 + colors.Length * 4;
            if (_sendBuffer.Length < required)
                _sendBuffer = new byte[required];

            int packetLen = BuildUpdateLedsPacket(_sendBuffer, (uint)deviceIndex, colors.Span);
            await _stream.WriteAsync(_sendBuffer.AsMemory(0, packetLen), ct).ConfigureAwait(false);
            return true;
        }
        catch
        {
            DisconnectUnlocked();
            return false;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public void Disconnect()
    {
        _ioLock.Wait();
        try { DisconnectUnlocked(); }
        finally { _ioLock.Release(); }
    }

    private void DisconnectUnlocked()
    {
        try { _stream?.Dispose(); } catch { /* ignore */ }
        try { _tcpClient?.Dispose(); } catch { /* ignore */ }
        _stream = null;
        _tcpClient = null;
    }

    private async Task SendPacketUnlockedAsync(uint devIdx, uint packetId, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        if (_stream is null)
            throw new IOException("OpenRGB stream disconnected.");

        int total = HeaderSize + payload.Length;
        if (_sendBuffer.Length < total)
            _sendBuffer = new byte[total];

        WriteHeader(_sendBuffer.AsSpan(0, HeaderSize), devIdx, packetId, (uint)payload.Length);
        if (!payload.IsEmpty)
            payload.Span.CopyTo(_sendBuffer.AsSpan(HeaderSize, payload.Length));

        await _stream.WriteAsync(_sendBuffer.AsMemory(0, total), ct).ConfigureAwait(false);
    }

    private async Task<(uint DevIdx, uint PacketId, byte[] Payload)> ReadExpectedPacketUnlockedAsync(uint expectedPacketId, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var pkt = await ReadPacketUnlockedAsync(ct).ConfigureAwait(false);
            if (pkt.PacketId == PacketDeviceListUpdated && expectedPacketId != PacketDeviceListUpdated)
                continue; // Skip asynchronous device-list-updated notifications during handshake
            return pkt;
        }

        throw new IOException($"Did not receive expected OpenRGB packet {expectedPacketId}.");
    }

    private async Task<(uint DevIdx, uint PacketId, byte[] Payload)> ReadPacketUnlockedAsync(CancellationToken ct)
    {
        if (_stream is null)
            throw new IOException("OpenRGB stream disconnected.");

        byte[] header = new byte[HeaderSize];
        await ReadExactAsync(_stream, header, ct).ConfigureAwait(false);

        if (header[0] != 'O' || header[1] != 'R' || header[2] != 'G' || header[3] != 'B')
            throw new InvalidDataException("Invalid OpenRGB packet magic.");

        uint devIdx = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
        uint packetId = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8, 4));
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12, 4));

        if (size > 16 * 1024 * 1024)
            throw new InvalidDataException("OpenRGB packet payload exceeds safe limit.");

        byte[] payload = size > 0 ? new byte[size] : Array.Empty<byte>();
        if (size > 0)
            await ReadExactAsync(_stream, payload, ct).ConfigureAwait(false);

        return (devIdx, packetId, payload);
    }

    private static async Task ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken ct)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), ct).ConfigureAwait(false);
            if (n == 0)
                throw new EndOfStreamException("OpenRGB server closed the connection.");
            read += n;
        }
    }

    public static OpenRgbDeviceInfo? ParseControllerData(int deviceIndex, ReadOnlySpan<byte> data, uint protoVersion)
    {
        try
        {
            int pos = 0;
            if (data.Length < 12) return null;

            _ = ReadU32(data, ref pos); // data_size
            int devType = (int)ReadU32(data, ref pos);
            string name = ReadLenString(data, ref pos);
            if (protoVersion >= 1)
                _ = ReadLenString(data, ref pos); // vendor
            _ = ReadLenString(data, ref pos); // description
            _ = ReadLenString(data, ref pos); // version
            _ = ReadLenString(data, ref pos); // serial
            _ = ReadLenString(data, ref pos); // location

            ushort numModes = ReadU16(data, ref pos);
            int activeModeIdx = (int)ReadU32(data, ref pos);
            int directModeIdx = -1;
            string activeModeName = "Unknown";
            byte[]? directModeRaw = null;

            for (int m = 0; m < numModes; m++)
            {
                int modeStart = pos;
                string modeName = ReadLenString(data, ref pos);
                if (m == activeModeIdx)
                    activeModeName = string.IsNullOrWhiteSpace(modeName) ? $"Mode #{m}" : modeName;

                _ = ReadU32(data, ref pos); // value
                _ = ReadU32(data, ref pos); // flags
                _ = ReadU32(data, ref pos); // speed_min
                _ = ReadU32(data, ref pos); // speed_max
                if (protoVersion >= 3)
                {
                    _ = ReadU32(data, ref pos); // brightness_min
                    _ = ReadU32(data, ref pos); // brightness_max
                }
                _ = ReadU32(data, ref pos); // colors_min
                _ = ReadU32(data, ref pos); // colors_max
                _ = ReadU32(data, ref pos); // speed
                if (protoVersion >= 3)
                    _ = ReadU32(data, ref pos); // brightness
                _ = ReadU32(data, ref pos); // direction
                _ = ReadU32(data, ref pos); // color_mode
                ushort modeColors = ReadU16(data, ref pos);
                pos += modeColors * 4;

                int modeEnd = pos;
                if (directModeIdx < 0 && modeName.Equals("Direct", StringComparison.OrdinalIgnoreCase))
                {
                    directModeIdx = m;
                    directModeRaw = data[modeStart..modeEnd].ToArray();
                }
            }

            ushort numZones = ReadU16(data, ref pos);
            int totalZoneLeds = 0;
            List<OpenRgbZoneCandidate>? unconfiguredZones = null;
            for (int z = 0; z < numZones; z++)
            {
                _ = ReadLenString(data, ref pos); // zone name
                uint zoneType = ReadU32(data, ref pos); // 0=Single, 1=Linear, 2=Matrix
                _ = ReadU32(data, ref pos);       // leds_min
                uint ledsMax = ReadU32(data, ref pos); // leds_max
                uint zoneLeds = ReadU32(data, ref pos); // leds_count
                totalZoneLeds += (int)zoneLeds;

                if (zoneLeds == 0 && ledsMax > 0 && zoneType == 1)
                {
                    unconfiguredZones ??= new List<OpenRgbZoneCandidate>();
                    unconfiguredZones.Add(new OpenRgbZoneCandidate(z, (int)Math.Min(ledsMax, 512)));
                }

                ushort matrixLen = ReadU16(data, ref pos);
                pos += matrixLen;

                // Protocol v4+: zone segments
                if (protoVersion >= 4)
                {
                    ushort numSegments = ReadU16(data, ref pos);
                    for (int s = 0; s < numSegments; s++)
                    {
                        _ = ReadLenString(data, ref pos); // segment name
                        _ = ReadU32(data, ref pos);       // segment type
                        _ = ReadU32(data, ref pos);       // start_idx
                        _ = ReadU32(data, ref pos);       // leds_count
                    }
                }

                // Protocol v5+: zone_flags
                if (protoVersion >= 5)
                {
                    _ = ReadU32(data, ref pos); // zone_flags
                }
            }

            ushort numLeds = ReadU16(data, ref pos);
            int effectiveLedCount = numLeds > 0 ? numLeds : totalZoneLeds;

            string typeName = devType switch
            {
                0 => "Motherboard",
                1 => "RAM",
                2 => "GPU",
                3 => "Cooler / AIO",
                4 => "LED Strip",
                5 => "Keyboard",
                6 => "Mouse",
                7 => "Mousepad",
                8 => "Headset",
                _ => "ARGB Device"
            };

            return new OpenRgbDeviceInfo(
                deviceIndex,
                string.IsNullOrWhiteSpace(name) ? $"Device #{deviceIndex}" : name,
                typeName,
                effectiveLedCount,
                directModeIdx,
                activeModeIdx,
                activeModeName,
                directModeRaw,
                numZones,
                unconfiguredZones);
        }
        catch
        {
            return new OpenRgbDeviceInfo(deviceIndex, $"OpenRGB Device #{deviceIndex}", "ARGB", 1, -1, -1, "Unknown", null, 0);
        }
    }

    private static uint ReadU32(ReadOnlySpan<byte> data, ref int pos)
    {
        uint val = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos, 4));
        pos += 4;
        return val;
    }

    private static ushort ReadU16(ReadOnlySpan<byte> data, ref int pos)
    {
        ushort val = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos, 2));
        pos += 2;
        return val;
    }

    private static string ReadLenString(ReadOnlySpan<byte> data, ref int pos)
    {
        ushort len = ReadU16(data, ref pos);
        if (len == 0)
            return string.Empty;
        var str = Encoding.UTF8.GetString(data.Slice(pos, len)).TrimEnd('\0');
        pos += len;
        return str;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Disconnect();
        _ioLock.Dispose();
    }
}
