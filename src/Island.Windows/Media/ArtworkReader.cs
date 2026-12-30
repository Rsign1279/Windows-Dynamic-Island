using System.Security.Cryptography;
using Island.Core.Media;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Island.Windows.Media;

/// <summary>Reads and checks the picture another app attached to its media session. All input is untrusted.</summary>
internal static class ArtworkReader
{
    public const int MaxBytes = 8 * 1024 * 1024;
    private const long MaxPixels = 40_000_000;
    private const uint SampleSize = 64;

    /// <summary>Null when there is no usable picture. Throws only on cancellation.</summary>
    public static async Task<Artwork?> ReadAsync(IRandomAccessStreamReference source, ArtworkCache cache, CancellationToken cancel)
    {
        try
        {
            using var stream = await source.OpenReadAsync().AsTask(cancel).ConfigureAwait(false);
            if (stream.Size > MaxBytes) return null;
            using var reader = stream.AsStreamForRead();
            using var copy = new MemoryStream((int)stream.Size);
            var chunk = new byte[64 * 1024];
            for (int read; (read = await reader.ReadAsync(chunk, cancel).ConfigureAwait(false)) > 0;)
            {
                if (copy.Length + read > MaxBytes) return null;
                copy.Write(chunk, 0, read);
            }
            if (copy.Length == 0) return null;

            var bytes = copy.ToArray();
            var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (cache.Get(hash) is { } known) return known;
            if (await SampleAsync(bytes, cancel).ConfigureAwait(false) is not { } pixels) return null;
            var artwork = new Artwork(bytes, hash, PaletteExtractor.Extract(pixels));
            cache.Add(artwork);
            return artwork;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null; // the app closed the stream, or the picture is damaged
        }
    }

    private static async Task<byte[]?> SampleAsync(byte[] bytes, CancellationToken cancel)
    {
        using var memory = new MemoryStream(bytes, writable: false);
        using var stream = memory.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancel).ConfigureAwait(false);
        uint w = decoder.PixelWidth, h = decoder.PixelHeight;
        if (w == 0 || h == 0 || (long)w * h > MaxPixels) return null;
        var scale = Math.Min(1.0, (double)SampleSize / Math.Max(w, h));
        var transform = new BitmapTransform
        {
            ScaledWidth = Math.Max(1, (uint)(w * scale)), ScaledHeight = Math.Max(1, (uint)(h * scale)),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Rgba8, BitmapAlphaMode.Straight, transform,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(cancel).ConfigureAwait(false);
        return data.DetachPixelData();
    }
}
