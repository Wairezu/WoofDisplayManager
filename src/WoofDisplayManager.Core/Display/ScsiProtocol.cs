using System.Buffers.Binary;
using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Display;

public readonly record struct PollResult(
    bool IsBooting,
    byte FblCode,
    int Width,
    int Height,
    bool IsBigEndian
);

public readonly record struct DisplayFrameGeometry(
    int ComposeWidth,
    int ComposeHeight,
    int WireWidth,
    int WireHeight,
    int WireRotateClockwiseDegrees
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
    /// Computes the upright logical compose canvas size and the exact hardware wire buffer geometry
    /// (240x320 portrait GRAM when swapWireAxes=true as used by 0402:3922 FBL 0x32/0x33 panels,
    /// or 320x240 landscape GRAM when swapWireAxes=false), plus the clockwise rotation needed
    /// to map the compose bitmap onto the wire bitmap with zero clipping.
    /// </summary>
    public static DisplayFrameGeometry ComputeFrameGeometry(DisplayRotation userRotation, bool swapWireAxes)
    {
        int angle = (int)userRotation;
        bool isPortraitCompose = userRotation is DisplayRotation.Rotate90 or DisplayRotation.Rotate270;
        int composeW = isPortraitCompose ? DisplayHeight : DisplayWidth;
        int composeH = isPortraitCompose ? DisplayWidth : DisplayHeight;

        int wireW = swapWireAxes ? DisplayHeight : DisplayWidth;
        int wireH = swapWireAxes ? DisplayWidth : DisplayHeight;

        // Matches TRCC ImageTo565 default arm: base=90° CW for 240x320 portrait GRAM (swapWireAxes=true),
        // or base=0° for 320x240 landscape GRAM (swapWireAxes=false), inverted with user orientation:
        //   swapWireAxes=true  (wire 240x320): 0°->90°, 90°->0°, 180°->270°, 270°->180°
        //   swapWireAxes=false (wire 320x240): 0°->0°, 90°->270°, 180°->180°, 270°->90°
        int baseAngle = swapWireAxes ? 90 : 0;
        int wireRotateCw = ((baseAngle - angle) % 360 + 360) % 360;

        return new DisplayFrameGeometry(composeW, composeH, wireW, wireH, wireRotateCw);
    }

    /// <summary>
    /// Rotates the upright compose bitmap onto the reusable wire canvas with exact pixel coverage
    /// (zero clipping, full matrix reset and Src clear before blit).
    /// </summary>
    public static void BlitRotatedToWire(
        SKBitmap composeSource,
        SKCanvas wireCanvas,
        int wireWidth,
        int wireHeight,
        int clockwiseDegrees)
    {
        wireCanvas.ResetMatrix();
        wireCanvas.Clear(SKColors.Black);

        int norm = ((clockwiseDegrees % 360) + 360) % 360;
        switch (norm)
        {
            case 90:
                wireCanvas.Translate(wireWidth, 0);
                wireCanvas.RotateDegrees(90);
                break;
            case 180:
                wireCanvas.Translate(wireWidth, wireHeight);
                wireCanvas.RotateDegrees(180);
                break;
            case 270:
                wireCanvas.Translate(0, wireHeight);
                wireCanvas.RotateDegrees(270);
                break;
        }

        wireCanvas.DrawBitmap(composeSource, 0, 0);
        wireCanvas.ResetMatrix();
    }

    /// <summary>
    /// Renders a high-contrast hardware diagnostic pattern (2px white border, 4 colored quadrants,
    /// orientation arrow, and resolution/FBL/endianness readout) to verify GRAM stride and color order.
    /// </summary>
    public static void RenderTestPattern(
        SKCanvas canvas,
        int width,
        int height,
        DisplayRotation rotation,
        bool swapWireAxes,
        byte fblCode,
        bool isBigEndian)
    {
        canvas.ResetMatrix();
        canvas.Clear(SKColors.Black);

        float halfW = width / 2f;
        float halfH = height / 2f;

        using var fill = new SKPaint { IsAntialias = false, Style = SKPaintStyle.Fill };

        // 4 distinct quadrants: Top-Left Red, Top-Right Green, Bottom-Left Blue, Bottom-Right Yellow
        fill.Color = new SKColor(0xD9, 0x1E, 0x18); // Red
        canvas.DrawRect(0, 0, halfW, halfH, fill);

        fill.Color = new SKColor(0x16, 0xA3, 0x4A); // Green
        canvas.DrawRect(halfW, 0, halfW, halfH, fill);

        fill.Color = new SKColor(0x25, 0x63, 0xEB); // Blue
        canvas.DrawRect(0, halfH, halfW, halfH, fill);

        fill.Color = new SKColor(0xEA, 0xB3, 0x08); // Yellow
        canvas.DrawRect(halfW, halfH, halfW, halfH, fill);

        // Crisp 2px outer white border (immediately reveals any stride/clipping mismatch)
        using var border = new SKPaint
        {
            IsAntialias = false,
            Style = SKPaintStyle.Stroke,
            Color = SKColors.White,
            StrokeWidth = 2f
        };
        canvas.DrawRect(1f, 1f, width - 2f, height - 2f, border);

        // Center dark badge for crisp legibility
        var badgeRect = new SKRect(18, halfH - 44, width - 18, halfH + 44);
        fill.Color = new SKColor(0, 0, 0, 215);
        canvas.DrawRoundRect(badgeRect, 8, 8, fill);
        canvas.DrawRoundRect(badgeRect, 8, 8, border);

        using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;
        using var bigFont = new SKFont(typeface, 20f) { Edging = SKFontEdging.Antialias };
        using var smallFont = new SKFont(typeface, 12f) { Edging = SKFontEdging.Antialias };
        using var textPaint = new SKPaint { IsAntialias = true, Color = SKColors.White };

        // Top indicator arrow + label
        canvas.DrawText($"▲ TOP {width}x{height}", halfW, halfH - 14, SKTextAlign.Center, bigFont, textPaint);

        string wireLabel = swapWireAxes ? "Wire 240x320" : "Wire 320x240";
        string fblLabel = fblCode > 0 ? $"FBL 0x{fblCode:X2}" : "FBL --";
        string endLabel = isBigEndian ? "BE" : "LE";
        canvas.DrawText($"Rot {(int)rotation}° • {wireLabel}", halfW, halfH + 12, SKTextAlign.Center, smallFont, textPaint);
        canvas.DrawText($"{fblLabel} • RGB565 {endLabel}", halfW, halfH + 30, SKTextAlign.Center, smallFont, textPaint);
    }

    /// <summary>
    /// Converts an SKBitmap (Bgra8888 or Rgba8888) into a packed 16-bit RGB565 buffer,
    /// honoring actual <see cref="SKBitmap.RowBytes"/> so row padding never corrupts scanlines.
    /// Zero heap allocations.
    /// </summary>
    public static unsafe void ConvertBitmapToRgb565(
        SKBitmap bitmap,
        Span<byte> rgb565Destination,
        bool bigEndian,
        float brightness = 1.0f)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        int width = bitmap.Width;
        int height = bitmap.Height;
        int pixelCount = width * height;
        if (rgb565Destination.Length < pixelCount * 2)
            throw new ArgumentException("RGB565 destination buffer is too small.", nameof(rgb565Destination));

        bool isBgra = bitmap.ColorType == SKColorType.Bgra8888;
        bool isRgba = bitmap.ColorType == SKColorType.Rgba8888;
        if (!isBgra && !isRgba)
            throw new NotSupportedException($"Unsupported SKColorType {bitmap.ColorType}. Expected Bgra8888 or Rgba8888.");

        int scale = (int)Math.Round(Math.Clamp(brightness, 0f, 1f) * 256f);
        if (scale <= 0)
        {
            rgb565Destination[..(pixelCount * 2)].Clear();
            return;
        }

        int rowBytes = bitmap.RowBytes;
        byte* basePtr = (byte*)bitmap.GetPixels();
        int dstIdx = 0;

        int rOffset = isBgra ? 2 : 0;
        int gOffset = 1;
        int bOffset = isBgra ? 0 : 2;

        if (scale >= 256)
        {
            for (int y = 0; y < height; y++)
            {
                byte* row = basePtr + (y * rowBytes);
                for (int x = 0; x < width; x++)
                {
                    int s = x * 4;
                    int r = row[s + rOffset];
                    int g = row[s + gOffset];
                    int b = row[s + bOffset];
                    ushort rgb565 = (ushort)(((r & 0xF8) << 8) | ((g & 0xFC) << 3) | (b >> 3));

                    if (bigEndian)
                    {
                        rgb565Destination[dstIdx] = (byte)(rgb565 >> 8);
                        rgb565Destination[dstIdx + 1] = (byte)(rgb565 & 0xFF);
                    }
                    else
                    {
                        rgb565Destination[dstIdx] = (byte)(rgb565 & 0xFF);
                        rgb565Destination[dstIdx + 1] = (byte)(rgb565 >> 8);
                    }
                    dstIdx += 2;
                }
            }
        }
        else
        {
            for (int y = 0; y < height; y++)
            {
                byte* row = basePtr + (y * rowBytes);
                for (int x = 0; x < width; x++)
                {
                    int s = x * 4;
                    int r = (row[s + rOffset] * scale) >> 8;
                    int g = (row[s + gOffset] * scale) >> 8;
                    int b = (row[s + bOffset] * scale) >> 8;
                    ushort rgb565 = (ushort)(((r & 0xF8) << 8) | ((g & 0xFC) << 3) | (b >> 3));

                    if (bigEndian)
                    {
                        rgb565Destination[dstIdx] = (byte)(rgb565 >> 8);
                        rgb565Destination[dstIdx + 1] = (byte)(rgb565 & 0xFF);
                    }
                    else
                    {
                        rgb565Destination[dstIdx] = (byte)(rgb565 & 0xFF);
                        rgb565Destination[dstIdx + 1] = (byte)(rgb565 >> 8);
                    }
                    dstIdx += 2;
                }
            }
        }
    }

    /// <summary>
    /// Converts a tightly-packed 32-bit BGRA8888 buffer into a 16-bit RGB565 buffer.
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
