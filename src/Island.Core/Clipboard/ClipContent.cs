using System.Buffers.Binary;

namespace Island.Core.Clipboard;

/// <summary>Something that was just copied, before it is stored.</summary>
/// <param name="Text">Text, URL, or newline-separated paths.</param>
public sealed record ClipContent(ClipKind Kind, string? Text, byte[]? ImagePng, string? SourceApp)
{
    /// <summary>Larger text is not recorded.</summary>
    public const int MaxTextLength = 1_000_000;
    /// <summary>Larger images are not recorded.</summary>
    public const int MaxImageBytes = 24 * 1024 * 1024;

    public static ClipContent FromText(string text, string? sourceApp) =>
        new(IsUrl(text) ? ClipKind.Url : ClipKind.Text, text, null, sourceApp);

    public static ClipContent FromFiles(IEnumerable<string> paths, string? sourceApp) =>
        new(ClipKind.Files, string.Join('\n', paths), null, sourceApp);

    public static ClipContent FromImage(byte[] png, string? sourceApp) => new(ClipKind.Image, null, png, sourceApp);

    /// <summary>One absolute http(s) address and nothing else.</summary>
    public static bool IsUrl(string text)
    {
        var s = text.AsSpan().Trim();
        return s.Length is > 8 and <= 4096
            && (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            && s.IndexOfAny(" \t\r\n") < 0
            && Uri.TryCreate(s.ToString(), UriKind.Absolute, out var uri) && uri.Host.Length > 0;
    }
}

/// <summary>Structural checks on PNG bytes, done without decoding.</summary>
public static class Png
{
    /// <summary>Guards against small files that decode to enormous bitmaps. 8K UHD is 33 million pixels.</summary>
    public const long MaxPixels = 64_000_000;

    /// <summary>
    /// Reads the dimensions and the true length. Clipboard memory blocks can be longer than the data in them, and
    /// the padding would otherwise change the content hash.
    /// </summary>
    public static bool TryMeasure(ReadOnlySpan<byte> data, out int width, out int height, out int length)
    {
        width = height = length = 0;
        if (data.Length < 33 || !data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
            || !data[12..].StartsWith("IHDR"u8)) return false;
        width = BinaryPrimitives.ReadInt32BigEndian(data[16..]);
        height = BinaryPrimitives.ReadInt32BigEndian(data[20..]);
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels) return false;

        long at = 8;
        while (at + 12 <= data.Length)
        {
            var chunk = data[(int)at..];
            at += 12L + BinaryPrimitives.ReadUInt32BigEndian(chunk);
            if (!chunk[4..].StartsWith("IEND"u8)) continue;
            if (at > data.Length) return false;
            length = (int)at;
            return true;
        }
        return false;
    }
}
