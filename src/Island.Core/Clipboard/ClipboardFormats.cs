using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Island.Core.Clipboard;

/// <summary>Conversions for device-independent bitmaps, the image format every Windows app understands.</summary>
public static class Dib
{
    private const int InfoHeader = 40;

    /// <summary>Prepends the file header that turns a CF_DIB block into a .bmp file. Null when the block is malformed.</summary>
    public static byte[]? ToBmp(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < InfoHeader) return null;
        var header = BinaryPrimitives.ReadUInt32LittleEndian(dib);
        long width = BinaryPrimitives.ReadInt32LittleEndian(dib[4..]), height = Math.Abs((long)BinaryPrimitives.ReadInt32LittleEndian(dib[8..]));
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]);
        var compression = BinaryPrimitives.ReadUInt32LittleEndian(dib[16..]);
        var colors = BinaryPrimitives.ReadUInt32LittleEndian(dib[32..]);
        if (header is < InfoHeader or > 124 || width <= 0 || height == 0 || width * height > Png.MaxPixels || colors > 256) return null;
        if (bits is not (1 or 4 or 8 or 16 or 24 or 32)) return null;

        if (colors == 0 && bits <= 8) colors = 1u << bits;
        // Channel masks follow a plain header; larger headers contain them.
        var masks = header != InfoHeader ? 0 : compression switch { 3 => 12, 6 => 16, _ => 0 };
        var pixels = header + masks + colors * 4;
        var needed = compression is 0 or 3 or 6 ? (width * bits + 31) / 32 * 4 * height : 1;
        if (pixels + needed > dib.Length) return null;

        var bmp = new byte[14 + dib.Length];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10), (int)(14 + pixels));
        dib.CopyTo(bmp.AsSpan(14));
        return bmp;
    }

    /// <summary>
    /// A 32-bit CF_DIB from top-down premultiplied BGRA. Blended onto white, because programs that read CF_DIB ignore alpha.
    /// </summary>
    public static byte[] FromPremultipliedBgra(ReadOnlySpan<byte> bgra, int width, int height)
    {
        var dib = new byte[InfoHeader + bgra.Length];
        BinaryPrimitives.WriteInt32LittleEndian(dib, InfoHeader);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), height);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(14), 32);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(20), bgra.Length);
        var stride = width * 4;
        for (var y = 0; y < height; y++)
        {
            var source = bgra.Slice(y * stride, stride);
            var target = dib.AsSpan(InfoHeader + (height - 1 - y) * stride, stride); // rows are stored bottom-up
            for (var x = 0; x < stride; x += 4)
            {
                var white = 255 - source[x + 3];
                for (var c = 0; c < 3; c++) target[x + c] = (byte)Math.Min(255, source[x + c] + white);
                target[x + 3] = 255;
            }
        }
        return dib;
    }

    /// <summary>
    /// Converts shell bitmaps from premultiplied to straight alpha in place. Some shell handlers leave alpha at zero
    /// everywhere, which means opaque.
    /// </summary>
    public static void ToStraightAlpha(Span<byte> bgra)
    {
        var opaque = true;
        for (var i = 3; i < bgra.Length && opaque; i += 4) opaque = bgra[i] == 0;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            int alpha = bgra[i + 3];
            if (opaque) bgra[i + 3] = 255;
            else if (alpha is > 0 and < 255)
                for (var c = 0; c < 3; c++) bgra[i + c] = (byte)Math.Min(255, bgra[i + c] * 255 / alpha);
        }
    }
}

/// <summary>The CF_HDROP layout: a 20-byte DROPFILES header and a double-null-terminated UTF-16 list.</summary>
public static class DropFiles
{
    public static byte[] Build(IEnumerable<string> paths)
    {
        var list = Encoding.Unicode.GetBytes(string.Concat(paths.Select(p => p + '\0')) + '\0');
        var data = new byte[20 + list.Length];
        MemoryMarshal.Write(data, 20);              // pFiles: offset of the list
        MemoryMarshal.Write(data.AsSpan(16), 1);    // fWide
        list.CopyTo(data, 20);
        return data;
    }
}
