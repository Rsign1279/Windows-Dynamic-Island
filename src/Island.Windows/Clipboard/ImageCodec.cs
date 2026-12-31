using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Island.Windows.Clipboard;

/// <summary>Image conversions through the codecs built into Windows.</summary>
internal static class ImageCodec
{
    private const double Dpi = 96;

    public static async Task<byte[]> EncodePngAsync(byte[] straightBgra, int width, int height)
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (uint)width, (uint)height, Dpi, Dpi, straightBgra);
        await encoder.FlushAsync();
        var bytes = new byte[stream.Size];
        await stream.AsStreamForRead(0).ReadExactlyAsync(bytes);
        return bytes;
    }

    /// <summary>Re-encodes any image Windows can decode.</summary>
    public static async Task<byte[]> ToPngAsync(byte[] encoded)
    {
        var (pixels, width, height) = await DecodeAsync(encoded, BitmapAlphaMode.Straight);
        return await EncodePngAsync(pixels, width, height);
    }

    /// <summary>Top-down BGRA.</summary>
    public static async Task<(byte[] Bgra, int Width, int Height)> DecodeAsync(byte[] encoded, BitmapAlphaMode alpha)
    {
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(encoded.AsBuffer());
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, alpha, new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return (pixels.DetachPixelData(), (int)decoder.PixelWidth, (int)decoder.PixelHeight);
    }
}
