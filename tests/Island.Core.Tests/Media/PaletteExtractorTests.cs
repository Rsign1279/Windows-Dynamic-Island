using System.Diagnostics;
using Island.Core.Media;

namespace Island.Core.Tests.Media;

public class PaletteExtractorTests
{
    private static byte[] Image(int size, Func<int, int, (int R, int G, int B, int A)> pixel)
    {
        var data = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var (r, g, b, a) = pixel(x, y);
                (data[(y * size + x) * 4], data[(y * size + x) * 4 + 1], data[(y * size + x) * 4 + 2], data[(y * size + x) * 4 + 3]) =
                    ((byte)r, (byte)g, (byte)b, (byte)a);
            }
        return data;
    }

    private static double ContrastOnBlack(Rgb c)
    {
        static double L(byte v) { var s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return (0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B) + 0.05) / 0.05;
    }

    private static int Spread(Rgb c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));

    public static TheoryData<int, int, int> Colors => new()
    {
        { 0, 0, 0 }, { 255, 255, 255 }, { 255, 0, 0 }, { 0, 255, 0 }, { 0, 0, 255 }, { 255, 0, 255 }, { 20, 5, 40 }, { 128, 128, 128 }, { 60, 40, 20 },
    };

    [Theory, MemberData(nameof(Colors))]
    public void Any_solid_color_is_legible_on_black(int r, int g, int b)
    {
        var p = PaletteExtractor.Extract(Image(32, (_, _) => (r, g, b, 255)));
        Assert.False(p.IsFallback);
        Assert.True(ContrastOnBlack(p.Primary) >= 4.5, $"primary {p.Primary}");
        Assert.True(ContrastOnBlack(p.Secondary) >= 3, $"secondary {p.Secondary}");
        Assert.True(ContrastOnBlack(p.Glow) < 2.5, $"glow {p.Glow}");
    }

    [Fact]
    public void Random_noise_is_legible_too()
    {
        var random = new Random(1);
        for (var i = 0; i < 50; i++)
        {
            int r = random.Next(256), g = random.Next(256), b = random.Next(256);
            var p = PaletteExtractor.Extract(Image(16, (_, _) => (random.Next(r + 1), random.Next(g + 1), random.Next(b + 1), 255)));
            Assert.True(ContrastOnBlack(p.Primary) >= 4.5);
        }
    }

    [Fact]
    public void Color_beats_a_larger_dull_area()
    {
        var p = PaletteExtractor.Extract(Image(64, (x, _) => x < 48 ? (24, 24, 26, 255) : (220, 60, 40, 255)));
        Assert.True(p.Primary.R > p.Primary.G + 40 && p.Primary.R > p.Primary.B + 40, p.Primary.ToString());
    }

    [Fact]
    public void Stray_pixels_do_not_set_the_accent()
    {
        var p = PaletteExtractor.Extract(Image(64, (x, y) => x == 0 && y < 8 ? (255, 0, 0, 255) : (40, 90, 200, 255)));
        Assert.True(p.Primary.B > p.Primary.R, p.Primary.ToString());
    }

    [Fact]
    public void Monochrome_art_stays_monochrome()
    {
        var p = PaletteExtractor.Extract(Image(64, (x, _) => (x * 4, x * 4, x * 4, 255)));
        Assert.True(Spread(p.Primary) <= 2 && Spread(p.Secondary) <= 2 && Spread(p.Glow) <= 2);
    }

    [Fact]
    public void Two_colors_give_two_accents()
    {
        var p = PaletteExtractor.Extract(Image(64, (x, _) => x < 32 ? (230, 120, 20, 255) : (20, 90, 220, 255)));
        Assert.NotEqual(p.Primary.B > p.Primary.R, p.Secondary.B > p.Secondary.R);
    }

    [Fact]
    public void Transparent_missing_and_tiny_input()
    {
        Assert.Equal(Palette.Neutral, PaletteExtractor.Extract([]));
        Assert.Equal(Palette.Neutral, PaletteExtractor.Extract([1, 2, 3]));
        Assert.Equal(Palette.Neutral, PaletteExtractor.Extract(Image(16, (_, _) => (255, 0, 0, 0))));
        Assert.False(PaletteExtractor.Extract([200, 30, 30, 255]).IsFallback);
        // Hidden color under full transparency is ignored.
        var p = PaletteExtractor.Extract(Image(16, (x, _) => x < 8 ? (255, 0, 0, 0) : (20, 60, 220, 255)));
        Assert.True(p.Primary.B > p.Primary.R);
    }

    [Fact]
    public void Deterministic_and_fast()
    {
        var random = new Random(7);
        var image = Image(64, (_, _) => (random.Next(256), random.Next(256), random.Next(256), 255));
        var first = PaletteExtractor.Extract(image);
        var fastest = TimeSpan.MaxValue; // the others may have been interrupted by a busy computer
        for (var i = 0; i < 20; i++)
        {
            var start = Stopwatch.GetTimestamp();
            Assert.Equal(first, PaletteExtractor.Extract(image));
            if (Stopwatch.GetElapsedTime(start) is var took && took < fastest) fastest = took;
        }
        Assert.True(fastest.TotalMilliseconds < 50, $"{fastest.TotalMilliseconds} ms");
    }
}
