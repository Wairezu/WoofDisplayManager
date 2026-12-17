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
}
