namespace Island.Core.Media;

/// <summary>
/// Picks accent colors from artwork: weighted k-means in OKLab, where distances match perceived differences, then a
/// remap to lightness and chroma that stay legible on black without glaring. Deterministic, no allocation per pixel.
/// </summary>
public static class PaletteExtractor
{
    private const int MaxSamples = 64 * 64, Bins = 16 * 16 * 16, MaxClusters = 6, Iterations = 6;
    private const double GreyChroma = 0.03; // below this a hue is not perceptible

    private readonly record struct Lab(double L, double A, double B)
    {
        public double Chroma => Math.Sqrt(A * A + B * B);
        public double DistanceTo(Lab o) => (L - o.L) * (L - o.L) + (A - o.A) * (A - o.A) + (B - o.B) * (B - o.B);
    }

    private struct Bin { public double W, L, A, B; public readonly Lab Color => new(L / W, A / W, B / W); }

    /// <param name="rgba">Straight (not premultiplied) RGBA, 4 bytes per pixel. Any length; large images are sampled.</param>
    public static Palette Extract(ReadOnlySpan<byte> rgba)
    {
        var pixels = rgba.Length / 4;
        if (pixels == 0) return Palette.Neutral;

        var bins = new Bin[Bins];
        var stride = (pixels + MaxSamples - 1) / MaxSamples;
        double total = 0;
        for (var i = 0; i < pixels; i += stride)
        {
            var p = rgba.Slice(i * 4, 4);
            if (p[3] < 32) continue;
            var weight = p[3] / 255.0;
            var lab = ToLab(p[0], p[1], p[2]);
            ref var bin = ref bins[(p[0] >> 4) << 8 | (p[1] >> 4) << 4 | p[2] >> 4];
            bin.W += weight; bin.L += lab.L * weight; bin.A += lab.A * weight; bin.B += lab.B * weight;
            total += weight;
        }
        if (total < 0.02 * ((pixels + stride - 1) / stride)) return Palette.Neutral; // practically transparent

        var points = Array.FindAll(bins, b => b.W > 0);
        var clusters = Cluster(points);

        // Prefer color over area, but not a stray pixel over the picture.
        double Score(Bin c)
        {
            var share = c.W / total;
            var lab = c.Color;
            var visible = Math.Clamp(lab.L / 0.35, 0.15, 1) * (lab.L > 0.95 ? 0.5 : 1);
            return share < 0.01 ? 0 : Math.Sqrt(share) * (0.04 + Math.Min(lab.Chroma, 0.2)) * visible;
        }

        var primary = clusters[0];
        foreach (var c in clusters) if (Score(c) > Score(primary)) primary = c;
        var main = primary.Color;
        var secondary = main;
        double best = 0;
        foreach (var c in clusters)
        {
            var contrast = Math.Sqrt(c.Color.DistanceTo(main));
            var score = Score(c) * Math.Min(contrast, 0.3);
            if (contrast > 0.08 && score > best) (best, secondary) = (score, c.Color);
        }

        return new(
            ToRgb(Legible(main, 0.74, 0.88)),
            ToRgb(Legible(secondary, 0.62, 0.72)),
            ToRgb(new(0.27, Limit(main, 0.06).A, Limit(main, 0.06).B)),
            IsFallback: false);
    }

    private static List<Bin> Cluster(Bin[] points)
    {
        // Seeds: the heaviest color, then repeatedly the color worst served by the seeds so far.
        var seeds = new List<Lab>(MaxClusters);
        var nearest = new double[points.Length];
        Array.Fill(nearest, double.MaxValue);
        var next = 0;
        for (var i = 1; i < points.Length; i++) if (points[i].W > points[next].W) next = i;
        while (seeds.Count < MaxClusters)
        {
            var seed = points[next].Color;
            seeds.Add(seed);
            double worst = 0;
            for (var i = 0; i < points.Length; i++)
            {
                nearest[i] = Math.Min(nearest[i], points[i].Color.DistanceTo(seed));
                if (nearest[i] * points[i].W > worst) (worst, next) = (nearest[i] * points[i].W, i);
            }
            if (worst < 1e-4) break;
        }

        var sums = new Bin[seeds.Count];
        for (var iteration = 0; iteration < Iterations; iteration++)
        {
            Array.Clear(sums);
            foreach (ref readonly var p in points.AsSpan())
            {
                var color = p.Color;
                var k = 0;
                for (var j = 1; j < seeds.Count; j++) if (color.DistanceTo(seeds[j]) < color.DistanceTo(seeds[k])) k = j;
                sums[k].W += p.W; sums[k].L += p.L; sums[k].A += p.A; sums[k].B += p.B;
            }
            for (var j = 0; j < seeds.Count; j++) if (sums[j].W > 0) seeds[j] = sums[j].Color;
        }
        return [.. sums.Where(s => s.W > 0)];
    }

    private static Lab Legible(Lab c, double minL, double maxL)
    {
        var limited = Limit(c, 0.16);
        // Compress the whole range instead of clipping it, so darker art still gives a darker accent.
        return limited with { L = minL + (maxL - minL) * Math.Clamp(c.L, 0, 1) };
    }

    private static Lab Limit(Lab c, double maxChroma)
    {
        var chroma = c.Chroma;
        if (chroma < GreyChroma) return c with { A = 0, B = 0 }; // do not invent a hue from noise
        return chroma <= maxChroma ? c : c with { A = c.A * maxChroma / chroma, B = c.B * maxChroma / chroma };
    }

    // OKLab, Björn Ottosson, https://bottosson.github.io/posts/oklab/
    private static Lab ToLab(byte r8, byte g8, byte b8)
    {
        double r = Linear[r8], g = Linear[g8], b = Linear[b8];
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return new(0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                   1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                   0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    /// <summary>Converts to sRGB, giving up chroma, never lightness or hue, for colors a screen cannot show.</summary>
    private static Rgb ToRgb(Lab c)
    {
        for (var scale = 1.0; ; scale -= 0.05)
        {
            double a = c.A * scale, b = c.B * scale;
            var l = Cube(c.L + 0.3963377774 * a + 0.2158037573 * b);
            var m = Cube(c.L - 0.1055613458 * a - 0.0638541728 * b);
            var s = Cube(c.L - 0.0894841775 * a - 1.2914855480 * b);
            var red = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s;
            var green = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s;
            var blue = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s;
            if (scale <= 0 || (InGamut(red) && InGamut(green) && InGamut(blue))) return new(Encode(red), Encode(green), Encode(blue));
        }
    }

    private static double Cube(double v) => v * v * v;
    private static bool InGamut(double v) => v is >= -0.001 and <= 1.001;
    private static byte Encode(double v)
    {
        v = Math.Clamp(v, 0, 1);
        return (byte)Math.Round(255 * (v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055));
    }

    private static readonly double[] Linear = [.. Enumerable.Range(0, 256).Select(i => i / 255.0)
        .Select(v => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4))];
}
