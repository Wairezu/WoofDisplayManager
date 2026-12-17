using System.Buffers.Binary;

namespace WoofDisplayManager.Core.Display;

public readonly record struct PollResult(
    bool IsBooting,
    byte FblCode,
    int Width,
    int Height,
    bool IsBigEndian
);

public static class ScsiProtocol
{
    public const ushort VendorId = 0x0402;
    public const ushort ProductId = 0x3922;
    public const string DeviceHardwareIdToken = "VID_0402&PID_3922";

    public const int DisplayWidth = 320;
    public const int DisplayHeight = 240;
    public const int PixelCount = DisplayWidth * DisplayHeight; // 76,800
    public const int FrameByteSize = PixelCount * 2; // 153,600 (0x25800)

    public const int CdbLength = 16;
    public const int PollBufferSize = 0xE100; // 57,600
    public const int InitBufferSize = 0xE100; // 57,600
    public const int ClearBufferSize = 0xE100; // 57,600

    public const int ChunkCount = 3;
    public const int Chunk0Offset = 0;
    public const int Chunk0Size = 0xE100; // 57,600
    public const int Chunk1Offset = Chunk0Size;
    public const int Chunk1Size = 0xE100; // 57,600
    public const int Chunk2Offset = Chunk0Size + Chunk1Size;
    public const int Chunk2Size = 0x9600; // 38,400

    public const byte OpCode = 0xF5;
    public const byte Fbl320x240LittleEndian = 0x32; // '2'
    public const byte Fbl320x240BigEndian = 0x33;    // '3'

    public static ReadOnlySpan<byte> BootSignature => [0xA1, 0xA2, 0xA3, 0xA4];

    public static void BuildPollCdb(Span<byte> cdb)
    {
        ValidateCdbSpan(cdb);
        cdb.Clear();
        cdb[0] = OpCode;
        cdb[1] = 0x00;
        cdb[2] = 0x00;
        cdb[3] = 0x00;
        BinaryPrimitives.WriteUInt32LittleEndian(cdb[12..16], PollBufferSize);
    }

    public static void BuildInitCdb(Span<byte> cdb)
    {
        ValidateCdbSpan(cdb);
        cdb.Clear();
        cdb[0] = OpCode;
        cdb[1] = 0x01;
        cdb[2] = 0x00;
        cdb[3] = 0x00;
        BinaryPrimitives.WriteUInt32LittleEndian(cdb[12..16], InitBufferSize);
    }

    public static void BuildFrameChunkCdb(int chunkIndex, Span<byte> cdb)
    {
        ValidateCdbSpan(cdb);
        var chunkSize = GetChunkSize(chunkIndex);

        cdb.Clear();
        cdb[0] = OpCode;
        cdb[1] = 0x01;
        cdb[2] = 0x01;
        cdb[3] = (byte)chunkIndex;
        BinaryPrimitives.WriteUInt32LittleEndian(cdb[12..16], (uint)chunkSize);
    }

    public static void BuildClearCdb(Span<byte> cdb)
    {
        ValidateCdbSpan(cdb);
        cdb.Clear();
        cdb[0] = OpCode;
        cdb[1] = 0x01;
        cdb[2] = 0x04;
        cdb[3] = 0x00;
        BinaryPrimitives.WriteUInt32LittleEndian(cdb[12..16], ClearBufferSize);
    }

    public static int GetChunkOffset(int chunkIndex) => chunkIndex switch
    {
        0 => Chunk0Offset,
        1 => Chunk1Offset,
        2 => Chunk2Offset,
        _ => throw new ArgumentOutOfRangeException(nameof(chunkIndex), chunkIndex, "Chunk index must be 0, 1, or 2.")
    };

    public static int GetChunkSize(int chunkIndex) => chunkIndex switch
    {
        0 => Chunk0Size,
        1 => Chunk1Size,
        2 => Chunk2Size,
        _ => throw new ArgumentOutOfRangeException(nameof(chunkIndex), chunkIndex, "Chunk index must be 0, 1, or 2.")
    };

    public static bool IsBootingResponse(ReadOnlySpan<byte> response)
    {
        if (response.Length < 8)
            return false;

        return response[4] == 0xA1
            && response[5] == 0xA2
            && response[6] == 0xA3
            && response[7] == 0xA4;
    }

    public static PollResult ParsePollResponse(ReadOnlySpan<byte> response)
    {
        if (response.Length < 8)
            return new PollResult(false, 0, DisplayWidth, DisplayHeight, false);

        if (IsBootingResponse(response))
            return new PollResult(true, response[0], DisplayWidth, DisplayHeight, false);

        byte fbl = response[0];
        bool isBigEndian = fbl is Fbl320x240BigEndian or 0x31; // FBL 51 ('3') or 49 ('1') use RGB565 Big-Endian
        return new PollResult(false, fbl, DisplayWidth, DisplayHeight, isBigEndian);
    }

    public static bool HasAnyNonZeroByte(ReadOnlySpan<byte> buffer)
    {
        for (int i = 0; i < buffer.Length; i++)
        {
            if (buffer[i] != 0)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Converts a 32-bit BGRA8888 frame buffer (e.g., SkiaSharp native surface) into a 16-bit RGB565 buffer.
    /// Zero heap allocations; operates entirely on caller-owned spans.
    /// </summary>
    public static void ConvertBgra8888ToRgb565(
        ReadOnlySpan<byte> bgraSource,
        Span<byte> rgb565Destination,
        bool bigEndian,
        float brightness = 1.0f)
    {
        if (bgraSource.Length % 4 != 0)
            throw new ArgumentException("BGRA source length must be a multiple of 4.", nameof(bgraSource));

        int pixelCount = bgraSource.Length / 4;
        if (rgb565Destination.Length < pixelCount * 2)
            throw new ArgumentException("RGB565 destination buffer is too small.", nameof(rgb565Destination));

        int scale = (int)Math.Round(Math.Clamp(brightness, 0f, 1f) * 256f);
        if (scale <= 0)
        {
            rgb565Destination[..(pixelCount * 2)].Clear();
            return;
        }

        if (scale >= 256)
        {
            if (bigEndian)
            {
                for (int i = 0, s = 0, d = 0; i < pixelCount; i++, s += 4, d += 2)
                {
                    int b = bgraSource[s];
                    int g = bgraSource[s + 1];
                    int r = bgraSource[s + 2];
                    ushort rgb565 = (ushort)(((r & 0xF8) << 8) | ((g & 0xFC) << 3) | (b >> 3));
                    rgb565Destination[d] = (byte)(rgb565 >> 8);
                    rgb565Destination[d + 1] = (byte)(rgb565 & 0xFF);
                }
            }
            else
            {
                for (int i = 0, s = 0, d = 0; i < pixelCount; i++, s += 4, d += 2)
                {
                    int b = bgraSource[s];
                    int g = bgraSource[s + 1];
                    int r = bgraSource[s + 2];
                    ushort rgb565 = (ushort)(((r & 0xF8) << 8) | ((g & 0xFC) << 3) | (b >> 3));
                    rgb565Destination[d] = (byte)(rgb565 & 0xFF);
                    rgb565Destination[d + 1] = (byte)(rgb565 >> 8);
                }
            }
        }
        else
        {
            if (bigEndian)
            {
                for (int i = 0, s = 0, d = 0; i < pixelCount; i++, s += 4, d += 2)
                {
                    int b = (bgraSource[s] * scale) >> 8;
                    int g = (bgraSource[s + 1] * scale) >> 8;
                    int r = (bgraSource[s + 2] * scale) >> 8;
                    ushort rgb565 = (ushort)(((r & 0xF8) << 8) | ((g & 0xFC) << 3) | (b >> 3));
                    rgb565Destination[d] = (byte)(rgb565 >> 8);
                    rgb565Destination[d + 1] = (byte)(rgb565 & 0xFF);
                }
            }
            else
            {
                for (int i = 0, s = 0, d = 0; i < pixelCount; i++, s += 4, d += 2)
                {
                    int b = (bgraSource[s] * scale) >> 8;
                    int g = (bgraSource[s + 1] * scale) >> 8;
                    int r = (bgraSource[s + 2] * scale) >> 8;
                    ushort rgb565 = (ushort)(((r & 0xF8) << 8) | ((g & 0xFC) << 3) | (b >> 3));
                    rgb565Destination[d] = (byte)(rgb565 & 0xFF);
                    rgb565Destination[d + 1] = (byte)(rgb565 >> 8);
                }
            }
        }
    }

    private static void ValidateCdbSpan(Span<byte> cdb)
    {
        if (cdb.Length < CdbLength)
            throw new ArgumentException($"CDB span must be at least {CdbLength} bytes.", nameof(cdb));
    }
}
