using System.Buffers.Binary;
using System.Text;
using Island.Core.Clipboard;

namespace Island.Core.Tests.Clipboard;

public class ClipboardFormatsTests
{
    private static byte[] Header(int width, int height, short bits, int compression = 0, int colors = 0, int size = 40, int extra = 0)
    {
        var dib = new byte[size + extra];
        BinaryPrimitives.WriteInt32LittleEndian(dib, size);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), height);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(14), bits);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(16), compression);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(32), colors);
        return dib;
    }

    [Theory]
    [InlineData(32, 0, 40, 0, 16, 54)]
    [InlineData(32, 3, 40, 0, 28, 66)]      // masks after the header
    [InlineData(32, 3, 124, 0, 16, 138)]    // masks inside a V5 header
    [InlineData(8, 0, 40, 0, 1032, 1078)]   // implicit 256-color palette
    [InlineData(8, 0, 40, 2, 16, 62)]
    public void Pixel_offset(short bits, int compression, int size, int colors, int extra, int offset)
    {
        var bmp = Dib.ToBmp(Header(2, -2, bits, compression, colors, size, extra))!;
        Assert.Equal("BM", Encoding.ASCII.GetString(bmp, 0, 2));
        Assert.Equal(offset, BinaryPrimitives.ReadInt32LittleEndian(bmp.AsSpan(10)));
    }

    [Fact]
    public void Malformed_blocks_are_rejected()
    {
        Assert.Null(Dib.ToBmp([]));
        Assert.Null(Dib.ToBmp(Header(2, 2, 32, extra: 15)));                 // truncated pixels
        Assert.Null(Dib.ToBmp(Header(100_000, 100_000, 32, extra: 64)));
        Assert.Null(Dib.ToBmp(Header(int.MaxValue, int.MinValue, 32, extra: 64)));
        Assert.Null(Dib.ToBmp(Header(-1, 1, 32, extra: 64)));
        Assert.Null(Dib.ToBmp(Header(1, 1, 32, colors: -1, extra: 64)));
        Assert.Null(Dib.ToBmp(Header(1, 1, 7, extra: 64)));
        var hugeHeader = Header(1, 1, 32, extra: 64);
        BinaryPrimitives.WriteInt32LittleEndian(hugeHeader, -1);
        Assert.Null(Dib.ToBmp(hugeHeader));
    }

    [Fact]
    public void Transparent_pixels_become_white_and_rows_flip()
    {
        byte[] top = [0, 0, 0, 0], bottom = [10, 20, 30, 255];
        var dib = Dib.FromPremultipliedBgra([.. top, .. bottom], 1, 2);
        Assert.Equal([10, 20, 30, 255, 255, 255, 255, 255], dib[40..]);
        Assert.NotNull(Dib.ToBmp(dib));
    }

    [Fact]
    public void Straight_alpha()
    {
        byte[] pixels = [64, 0, 0, 128, 9, 9, 9, 255, 0, 0, 0, 0];
        Dib.ToStraightAlpha(pixels);
        Assert.Equal([127, 0, 0, 128, 9, 9, 9, 255, 0, 0, 0, 0], pixels);
        byte[] noAlpha = [1, 2, 3, 0];
        Dib.ToStraightAlpha(noAlpha);
        Assert.Equal([1, 2, 3, 255], noAlpha);
    }

    [Fact]
    public void Drop_files_layout()
    {
        var data = DropFiles.Build([@"C:\a", @"C:\é"]);
        Assert.Equal(20, data[0]);
        Assert.Equal(1, data[16]);
        Assert.Equal("C:\\a\0C:\\é\0\0", Encoding.Unicode.GetString(data, 20, data.Length - 20));
    }
}
