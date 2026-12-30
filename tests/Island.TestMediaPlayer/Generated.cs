using System.Buffers.Binary;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Island.TestMediaPlayer;

/// <summary>Original artwork and sound, made from the track number.</summary>
internal static class Generated
{
    /// <summary>Two-tone tile with rings; each track has its own hue, 137.5 degrees from the one before.</summary>
    public static async Task<RandomAccessStreamReference> ArtworkAsync(int track)
    {
        const int size = 300;
        var pixels = new byte[size * size * 4];
        var hue = track * 137.5 % 360;
        var (r1, g1, b1) = Color(hue, 0.75, 0.85);
        var (r2, g2, b2) = Color(hue + 40, 0.8, 0.25);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var distance = Math.Sqrt(Math.Pow(x - size * 0.7, 2) + Math.Pow(y - size * 0.3, 2));
                var ring = (int)(distance / (18 + track % 5 * 4)) % 2 == 0;
                var i = (y * size + x) * 4;
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = ring ? (r1, g1, b1, (byte)255) : (r2, g2, b2, (byte)255);
            }
        }
        var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Rgba8, BitmapAlphaMode.Ignore, size, size, 96, 96, pixels);
        await encoder.FlushAsync();
        return RandomAccessStreamReference.CreateFromStream(stream);
    }

    /// <summary>Two seconds of a quiet pulsing chord as 16-bit mono WAV. Whole periods, so it loops without a click.</summary>
    public static byte[] Tone(int track)
    {
        const int rate = 48_000, seconds = 2;
        var wav = new byte[44 + rate * seconds * 2];
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), rate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16);
        "data"u8.CopyTo(wav.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), rate * seconds * 2);
        var root = 110 + track % 8 * 15;
        for (var n = 0; n < rate * seconds; n++)
        {
            var t = (double)n / rate;
            double Voice(int hz, int pulses) => Math.Sin(Math.Tau * hz * t) * (0.5 - 0.5 * Math.Cos(Math.Tau * pulses * t));
            var sample = 0.12 * (Voice(root, 1) + Voice(root * 3, 2) + 0.6 * Voice(root * 12, 4));
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + n * 2), (short)(sample * short.MaxValue));
        }
        return wav;
    }

    private static (byte, byte, byte) Color(double hue, double saturation, double value)
    {
        byte Channel(double n)
        {
            var k = (n + hue / 60) % 6;
            return (byte)(255 * (value - value * saturation * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1))));
        }
        return (Channel(5), Channel(3), Channel(1));
    }
}
