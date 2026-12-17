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

public sealed record OpenRgbDeviceInfo(
    int DeviceIndex,
    string Name,
    string DeviceType,
    int LedCount,
    int DirectModeIndex,
    int ActiveModeIndex = -1,
    string ActiveModeName = "Unknown",
    byte[]? DirectModeRawBytes = null
)
{
    public bool IsDirectModeActive =>
        (DirectModeIndex >= 0 && ActiveModeIndex == DirectModeIndex)
        || ActiveModeName.Equals("Direct", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Lightweight, zero-dependency OpenRGB SDK binary TCP client (Protocol v3/v2/v1, default 127.0.0.1:6742).
/// Automatically negotiates SDK protocol version and switches devices into "Direct" mode via UpdateMode (1100)
/// or SetCustomMode (1101) so ASUS X670E and DDR5 RAM controllers accept live UpdateLeds packets reliably.
/// </summary>
public sealed class OpenRgbSdkClient : IDisposable
{
    public const int HeaderSize = 16;
    public const uint PacketRequestControllerCount = 0;
    public const uint PacketRequestControllerData = 1;
    public const uint PacketRequestProtocolVersion = 40;
    public const uint PacketSetClientName = 50;
    public const uint PacketUpdateLeds = 1050;
    public const uint PacketUpdateMode = 1100;
    public const uint PacketSetCustomMode = 1101;
    public const uint SupportedProtocolVersion = 3;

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
    /// Builds a binary NET_PACKET_ID_RGBCONTROLLER_UPDATEMODE (1100) packet using the exact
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

            // 1. Negotiate protocol version (OpenRGB SDK v3 compatible with OpenRGB 0.7..1.0+)
            byte[] verPayload = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(verPayload, SupportedProtocolVersion);
            await SendPacketUnlockedAsync(0, PacketRequestProtocolVersion, verPayload, ct).ConfigureAwait(false);
            var (_, _, verResp) = await ReadPacketUnlockedAsync(ct).ConfigureAwait(false);
            uint serverVer = verResp.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(verResp) : 0;
            _negotiatedVersion = Math.Min(serverVer, SupportedProtocolVersion);

            // 2. Register client name
            byte[] nameBytes = Encoding.UTF8.GetBytes("WoofDisplayHub\0");
            await SendPacketUnlockedAsync(0, PacketSetClientName, nameBytes, ct).ConfigureAwait(false);

            // 3. Query controller count
            await SendPacketUnlockedAsync(0, PacketRequestControllerCount, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);
            var (_, _, countResp) = await ReadPacketUnlockedAsync(ct).ConfigureAwait(false);
            uint count = countResp.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(countResp) : 0;

            var devices = new List<OpenRgbDeviceInfo>((int)Math.Min(count, 64));
            byte[] protoArg = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(protoArg, _negotiatedVersion);

            for (uint i = 0; i < count && i < 64; i++)
            {
                await SendPacketUnlockedAsync(
                    i,
                    PacketRequestControllerData,
                    _negotiatedVersion >= 1 ? protoArg : ReadOnlyMemory<byte>.Empty,
                    ct).ConfigureAwait(false);

                var (_, _, data) = await ReadPacketUnlockedAsync(ct).ConfigureAwait(false);
                var parsed = ParseControllerData((int)i, data, _negotiatedVersion);
                if (parsed is not null)
                {
                    var activated = await ActivateDirectModeUnlockedAsync(parsed, ct).ConfigureAwait(false);
                    devices.Add(activated);
                }
            }

            return devices;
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

    public async Task<OpenRgbDeviceInfo> EnsureDirectModeAsync(OpenRgbDeviceInfo device, CancellationToken ct = default)
    {
        if (!IsConnected || device.IsDirectModeActive)
            return device;

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_stream is null)
                return device;
            return await ActivateDirectModeUnlockedAsync(device, ct).ConfigureAwait(false);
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

    private async Task<OpenRgbDeviceInfo> ActivateDirectModeUnlockedAsync(OpenRgbDeviceInfo dev, CancellationToken ct)
    {
        if (_stream is null)
            return dev;

        // If device exposes a "Direct" mode and it is not currently active, switch explicitly via UpdateMode (1100)
        if (dev.DirectModeIndex >= 0)
        {
            if (!dev.IsDirectModeActive)
            {
                if (dev.DirectModeRawBytes is { Length: > 0 })
                {
                    int needed = HeaderSize + 8 + dev.DirectModeRawBytes.Length;
                    if (_sendBuffer.Length < needed)
                        _sendBuffer = new byte[needed];

                    int len = BuildUpdateModePacket(_sendBuffer, (uint)dev.DeviceIndex, dev.DirectModeIndex, dev.DirectModeRawBytes);
                    await _stream.WriteAsync(_sendBuffer.AsMemory(0, len), ct).ConfigureAwait(false);
                }
                else
                {
                    await SendPacketUnlockedAsync((uint)dev.DeviceIndex, PacketSetCustomMode, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);
                }

                return dev with { ActiveModeIndex = dev.DirectModeIndex, ActiveModeName = "Direct" };
            }

            return dev;
        }

        // Fallback for controllers without an explicit "Direct" mode name: request SetCustomMode (1101)
        await SendPacketUnlockedAsync((uint)dev.DeviceIndex, PacketSetCustomMode, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);
        return dev;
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
            for (int z = 0; z < numZones; z++)
            {
                _ = ReadLenString(data, ref pos); // zone name
                _ = ReadU32(data, ref pos); // zone type
                _ = ReadU32(data, ref pos); // leds_min
                _ = ReadU32(data, ref pos); // leds_max
                _ = ReadU32(data, ref pos); // leds_count
                ushort matrixLen = ReadU16(data, ref pos);
                pos += matrixLen;
            }

            ushort numLeds = ReadU16(data, ref pos);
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
                numLeds,
                directModeIdx,
                activeModeIdx,
                activeModeName,
                directModeRaw);
        }
        catch
        {
            return new OpenRgbDeviceInfo(deviceIndex, $"OpenRGB Device #{deviceIndex}", "ARGB", 1, -1, -1, "Unknown", null);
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
