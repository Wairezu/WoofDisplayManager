using System.Runtime.InteropServices;
using WoofDisplayManager.Core.Display;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class ScsiProtocolTests
{
    [Fact]
    public void BuildPollCdb_MatchesThermalrightSpec()
    {
        Span<byte> cdb = stackalloc byte[16];
        ScsiProtocol.BuildPollCdb(cdb);

        byte[] expected = [0xF5, 0x00, 0x00, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0x00, 0xE1, 0x00, 0x00];
        Assert.Equal(expected, cdb.ToArray());
    }

    [Fact]
    public void BuildInitCdb_MatchesThermalrightSpec()
    {
        Span<byte> cdb = stackalloc byte[16];
        ScsiProtocol.BuildInitCdb(cdb);

        byte[] expected = [0xF5, 0x01, 0x00, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0x00, 0xE1, 0x00, 0x00];
        Assert.Equal(expected, cdb.ToArray());
    }

    [Theory]
    [InlineData(0, 0x00, 0xE1, 0x00, 0x00)]
    [InlineData(1, 0x00, 0xE1, 0x00, 0x00)]
    [InlineData(2, 0x00, 0x96, 0x00, 0x00)]
    public void BuildFrameChunkCdb_MatchesChunkLengthsAndIndexes(
        int chunkIndex, byte len0, byte len1, byte len2, byte len3)
    {
        Span<byte> cdb = stackalloc byte[16];
        ScsiProtocol.BuildFrameChunkCdb(chunkIndex, cdb);

        Assert.Equal(0xF5, cdb[0]);
        Assert.Equal(0x01, cdb[1]);
        Assert.Equal(0x01, cdb[2]);
        Assert.Equal((byte)chunkIndex, cdb[3]);
        Assert.Equal(len0, cdb[12]);
        Assert.Equal(len1, cdb[13]);
        Assert.Equal(len2, cdb[14]);
        Assert.Equal(len3, cdb[15]);
    }

    [Fact]
    public void FrameChunkSizes_SumToExact320x240Rgb565Size()
    {
        int total = ScsiProtocol.GetChunkSize(0)
            + ScsiProtocol.GetChunkSize(1)
            + ScsiProtocol.GetChunkSize(2);

        Assert.Equal(153_600, total);
        Assert.Equal(0x25800, total);
        Assert.Equal(ScsiProtocol.FrameByteSize, total);
    }

    [Fact]
    public void BuildClearCdb_MatchesThermalrightSpec()
    {
        Span<byte> cdb = stackalloc byte[16];
        ScsiProtocol.BuildClearCdb(cdb);

        byte[] expected = [0xF5, 0x01, 0x04, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0x00, 0xE1, 0x00, 0x00];
        Assert.Equal(expected, cdb.ToArray());
    }

    [Fact]
    public void ParsePollResponse_DetectsBootSignature()
    {
        byte[] response = new byte[16];
        response[4] = 0xA1;
        response[5] = 0xA2;
        response[6] = 0xA3;
        response[7] = 0xA4;

        var result = ScsiProtocol.ParsePollResponse(response);
        Assert.True(result.IsBooting);
    }

    [Theory]
    [InlineData(0x31, true)]
    [InlineData(0x32, false)]
    [InlineData(0x33, true)]
    public void ParsePollResponse_DetectsFblAndEndianness(byte fbl, bool expectedBigEndian)
    {
        byte[] response = new byte[16];
        response[0] = fbl;

        var result = ScsiProtocol.ParsePollResponse(response);
        Assert.False(result.IsBooting);
        Assert.Equal(fbl, result.FblCode);
        Assert.Equal(expectedBigEndian, result.IsBigEndian);
        Assert.Equal(320, result.Width);
        Assert.Equal(240, result.Height);
    }

    [Fact]
    public void HasAnyNonZeroByte_DetectsShortPollPayload()
    {
        byte[] empty = new byte[64];
        Assert.False(ScsiProtocol.HasAnyNonZeroByte(empty));

        empty[0] = 0x32;
        Assert.True(ScsiProtocol.HasAnyNonZeroByte(empty));
    }

    [Fact]
    public void ConvertBgra8888ToRgb565_EncodesPrimaryColorsLittleAndBigEndian()
    {
        // Pixels in BGRA order: Pure Red, Pure Green, Pure Blue, Pure White
        byte[] bgra =
        [
            0x00, 0x00, 0xFF, 0xFF, // Red   -> 0xF800
            0x00, 0xFF, 0x00, 0xFF, // Green -> 0x07E0
            0xFF, 0x00, 0x00, 0xFF, // Blue  -> 0x001F
            0xFF, 0xFF, 0xFF, 0xFF  // White -> 0xFFFF
        ];

        byte[] le = new byte[8];
        ScsiProtocol.ConvertBgra8888ToRgb565(bgra, le, bigEndian: false, brightness: 1.0f);
        Assert.Equal([0x00, 0xF8, 0xE0, 0x07, 0x1F, 0x00, 0xFF, 0xFF], le);

        byte[] be = new byte[8];
        ScsiProtocol.ConvertBgra8888ToRgb565(bgra, be, bigEndian: true, brightness: 1.0f);
        Assert.Equal([0xF8, 0x00, 0x07, 0xE0, 0x00, 0x1F, 0xFF, 0xFF], be);
    }

    [Fact]
    public void ConvertBgra8888ToRgb565_ScalesBrightnessCorrectly()
    {
        byte[] whiteBgra = [0xFF, 0xFF, 0xFF, 0xFF];
        byte[] output = new byte[2];

        ScsiProtocol.ConvertBgra8888ToRgb565(whiteBgra, output, bigEndian: false, brightness: 0f);
        Assert.Equal([0x00, 0x00], output);

        ScsiProtocol.ConvertBgra8888ToRgb565(whiteBgra, output, bigEndian: false, brightness: 0.5f);
        ushort halfWhite = (ushort)(output[0] | (output[1] << 8));
        // 50% of 255 = 127 -> R5=15 (0x0F << 11 = 0x7800), G6=31 (0x1F << 5 = 0x03E0), B5=15 (0x000F) => 0x7BEF
        Assert.Equal(0x7BEF, halfWhite);
    }

    [Fact]
    public void NativeScsiPassThroughDirect_HasExactWindowsAbiLayout()
    {
        int expectedSize = IntPtr.Size == 8 ? 56 : 44;
        Assert.Equal(expectedSize, Marshal.SizeOf<NativeScsiInterop.ScsiPassThroughDirect>());

        Assert.Equal(12, (int)Marshal.OffsetOf<NativeScsiInterop.ScsiPassThroughDirect>(
            nameof(NativeScsiInterop.ScsiPassThroughDirect.DataTransferLength)));
        Assert.Equal(IntPtr.Size == 8 ? 24 : 20, (int)Marshal.OffsetOf<NativeScsiInterop.ScsiPassThroughDirect>(
            nameof(NativeScsiInterop.ScsiPassThroughDirect.DataBuffer)));
        Assert.Equal(IntPtr.Size == 8 ? 36 : 28, (int)Marshal.OffsetOf<NativeScsiInterop.ScsiPassThroughDirect>(
            nameof(NativeScsiInterop.ScsiPassThroughDirect.Cdb)));
        Assert.Equal(expectedSize, (int)Marshal.OffsetOf<NativeScsiInterop.ScsiPassThroughDirectWithSense>(
            nameof(NativeScsiInterop.ScsiPassThroughDirectWithSense.SenseBuf)));
    }

    [Fact]
    public void AppConfig_DefaultsToRotate90AndSwapWireAxesTrue()
    {
        var cfg = new WoofDisplayManager.Core.Models.AppConfig();
        Assert.Equal(WoofDisplayManager.Core.Models.DisplayRotation.Rotate90, cfg.Display.Rotation);
        Assert.True(cfg.Display.SwapWireAxes);
    }

    [Theory]
    [InlineData(WoofDisplayManager.Core.Models.DisplayRotation.Rotate0, true, 320, 240, 240, 320, 90)]
    [InlineData(WoofDisplayManager.Core.Models.DisplayRotation.Rotate90, true, 240, 320, 240, 320, 0)]
    [InlineData(WoofDisplayManager.Core.Models.DisplayRotation.Rotate180, true, 320, 240, 240, 320, 270)]
    [InlineData(WoofDisplayManager.Core.Models.DisplayRotation.Rotate270, true, 240, 320, 240, 320, 180)]
    [InlineData(WoofDisplayManager.Core.Models.DisplayRotation.Rotate0, false, 320, 240, 320, 240, 0)]
    [InlineData(WoofDisplayManager.Core.Models.DisplayRotation.Rotate90, false, 240, 320, 320, 240, 270)]
    [InlineData(WoofDisplayManager.Core.Models.DisplayRotation.Rotate180, false, 320, 240, 320, 240, 180)]
    [InlineData(WoofDisplayManager.Core.Models.DisplayRotation.Rotate270, false, 240, 320, 320, 240, 90)]
    public void ComputeFrameGeometry_MatchesPortraitAndLandscapeWireGram(
        WoofDisplayManager.Core.Models.DisplayRotation rotation,
        bool swapWireAxes,
        int expComposeW, int expComposeH,
        int expWireW, int expWireH,
        int expWireRotateCw)
    {
        var g = ScsiProtocol.ComputeFrameGeometry(rotation, swapWireAxes);

        Assert.Equal(expComposeW, g.ComposeWidth);
        Assert.Equal(expComposeH, g.ComposeHeight);
        Assert.Equal(expWireW, g.WireWidth);
        Assert.Equal(expWireH, g.WireHeight);
        Assert.Equal(expWireRotateCw, g.WireRotateClockwiseDegrees);
        Assert.Equal(ScsiProtocol.PixelCount, g.WireWidth * g.WireHeight);
    }

    [Fact]
    public void BlitRotatedToWire_MapsAllFourCornersWithoutClippingAt90And270()
    {
        using var src = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(320, 240, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque));
        using (var c = new SkiaSharp.SKCanvas(src))
        {
            c.Clear(SkiaSharp.SKColors.Black);
            using var p = new SkiaSharp.SKPaint();
            // Distinct corner blocks (10x10)
            p.Color = SkiaSharp.SKColors.Red; c.DrawRect(0, 0, 10, 10, p);           // TL
            p.Color = SkiaSharp.SKColors.Lime; c.DrawRect(310, 0, 10, 10, p);        // TR
            p.Color = SkiaSharp.SKColors.Blue; c.DrawRect(0, 230, 10, 10, p);        // BL
            p.Color = SkiaSharp.SKColors.Yellow; c.DrawRect(310, 230, 10, 10, p);    // BR
        }

        using var wire240x320 = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(240, 320, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque));
        using var wireCanvas = new SkiaSharp.SKCanvas(wire240x320);

        // 90° CW: TL(0,0)->(239,0), TR(319,0)->(239,319), BL(0,239)->(0,0), BR(319,239)->(0,319)
        ScsiProtocol.BlitRotatedToWire(src, wireCanvas, 240, 320, 90);
        Assert.Equal(SkiaSharp.SKColors.Red, wire240x320.GetPixel(235, 5));
        Assert.Equal(SkiaSharp.SKColors.Lime, wire240x320.GetPixel(235, 315));
        Assert.Equal(SkiaSharp.SKColors.Blue, wire240x320.GetPixel(5, 5));
        Assert.Equal(SkiaSharp.SKColors.Yellow, wire240x320.GetPixel(5, 315));

        // 270° CW: TL(0,0)->(0,319), TR(319,0)->(0,0), BL(0,239)->(239,319), BR(319,239)->(239,0)
        ScsiProtocol.BlitRotatedToWire(src, wireCanvas, 240, 320, 270);
        Assert.Equal(SkiaSharp.SKColors.Red, wire240x320.GetPixel(5, 315));
        Assert.Equal(SkiaSharp.SKColors.Lime, wire240x320.GetPixel(5, 5));
        Assert.Equal(SkiaSharp.SKColors.Blue, wire240x320.GetPixel(235, 315));
        Assert.Equal(SkiaSharp.SKColors.Yellow, wire240x320.GetPixel(235, 5));
    }

    [Theory]
    [InlineData(SkiaSharp.SKColorType.Bgra8888)]
    [InlineData(SkiaSharp.SKColorType.Rgba8888)]
    public void ConvertBitmapToRgb565_Encodes240x320PortraitStrideAccurately(SkiaSharp.SKColorType colorType)
    {
        using var bmp = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(240, 320, colorType, SkiaSharp.SKAlphaType.Opaque));
        using (var c = new SkiaSharp.SKCanvas(bmp))
        {
            c.Clear(SkiaSharp.SKColors.Blue); // 0x001F
            using var red = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Red }; // 0xF800
            c.DrawRect(0, 0, 240, 1, red); // Row 0 pure red
        }

        byte[] outBuf = new byte[ScsiProtocol.FrameByteSize];
        ScsiProtocol.ConvertBitmapToRgb565(bmp, outBuf, bigEndian: false, brightness: 1.0f);

        // First pixel of row 0 (0,0) = Red -> LE [0x00, 0xF8]
        Assert.Equal(0x00, outBuf[0]);
        Assert.Equal(0xF8, outBuf[1]);
        // Last pixel of row 0 (239,0) = Red -> byte offset 239*2 = 478
        Assert.Equal(0x00, outBuf[478]);
        Assert.Equal(0xF8, outBuf[479]);
        // First pixel of row 1 (0,1) = Blue -> byte offset 240*2 = 480 -> LE [0x1F, 0x00]
        Assert.Equal(0x1F, outBuf[480]);
        Assert.Equal(0x00, outBuf[481]);
    }

    [Fact]
    public void RenderTestPattern_DrawsCrispWhiteBorderAndFourQuadrants()
    {
        using var bmp = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(240, 320, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque));
        using var c = new SkiaSharp.SKCanvas(bmp);

        ScsiProtocol.RenderTestPattern(c, 240, 320, WoofDisplayManager.Core.Models.DisplayRotation.Rotate90, true, 0x32, false);

        // Top-left border pixel is white
        Assert.Equal(SkiaSharp.SKColors.White, bmp.GetPixel(1, 1));
        // Quadrants: TL red-dominant, TR green-dominant, BL blue-dominant, BR yellow (R+G)
        var tl = bmp.GetPixel(20, 20);
        var tr = bmp.GetPixel(220, 20);
        var bl = bmp.GetPixel(20, 300);
        var br = bmp.GetPixel(220, 300);

        Assert.True(tl.Red > 180 && tl.Green < 60 && tl.Blue < 60);
        Assert.True(tr.Green > 140 && tr.Red < 60);
        Assert.True(bl.Blue > 180 && bl.Red < 60);
        Assert.True(br.Red > 180 && br.Green > 150 && br.Blue < 60);
    }
}
