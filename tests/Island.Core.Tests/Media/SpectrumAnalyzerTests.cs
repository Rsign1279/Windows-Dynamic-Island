using Island.Core.Media;

namespace Island.Core.Tests.Media;

public class SpectrumAnalyzerTests
{
    private const int Rate = 48_000;
    private readonly SpectrumAnalyzer _a = new(8, Rate);
    private double _now;

    private float[] Play(Func<int, float> sample, double seconds = 0.5, int channels = 2)
    {
        var bands = new float[_a.BandCount];
        var chunk = new float[Rate / 60 * channels];
        var n = 0;
        for (var end = _now + seconds; _now < end; _now += 1 / 60.0)
        {
            for (var f = 0; f < chunk.Length / channels; f++, n++)
                for (var c = 0; c < channels; c++) chunk[f * channels + c] = sample(n);
            _a.Write(chunk, channels, _now);
            _a.Read(bands, _now);
        }
        return bands;
    }

    private static Func<int, float> Sine(double hz, double gain = 0.5) => n => (float)(gain * Math.Sin(2 * Math.PI * hz * n / Rate));

    [Fact]
    public void Silence_is_zero() => Assert.All(Play(_ => 0f), v => Assert.Equal(0f, v));

    [Fact]
    public void Nothing_written_is_zero()
    {
        var bands = new float[12];
        Array.Fill(bands, 9f);
        _a.Read(bands, 1);
        Assert.All(bands, v => Assert.Equal(0f, v));
    }

    [Theory]
    [InlineData(70, 0)] [InlineData(9000, 7)] [InlineData(850, 4)]
    public void Tone_lands_in_its_band(double hz, int band)
    {
        var bands = Play(Sine(hz));
        Assert.Equal(band, Array.IndexOf(bands, bands.Max()));
        Assert.True(bands[band] > 0.6f);
        Assert.True(bands[band == 0 ? 7 : 0] < 0.1f);
    }

    [Fact]
    public void Levels_stay_in_range_for_hostile_samples()
    {
        var odd = new[] { float.NaN, float.PositiveInfinity, float.MaxValue, -float.MaxValue, 1e30f };
        Assert.All(Play(n => odd[n % odd.Length]), v => Assert.InRange(v, 0f, 1f));
        Assert.All(Play(Sine(440, 1)), v => Assert.InRange(v, 0f, 1f));
    }

    [Fact]
    public void Falls_to_exactly_zero_when_the_stream_stops_delivering()
    {
        var bands = Play(Sine(440));
        var loud = bands.Max();
        for (var i = 0; i < 12; i++) _a.Read(bands, _now += 1 / 60.0);
        Assert.InRange(bands.Max(), 0.01f, loud); // smooth, not a cut
        for (var i = 0; i < 120; i++) _a.Read(bands, _now += 1 / 60.0);
        Assert.All(bands, v => Assert.Equal(0f, v));
    }

    [Fact]
    public void Clock_that_runs_backwards_is_harmless()
    {
        var bands = Play(Sine(440));
        _a.Read(bands, -5);
        Assert.All(bands, v => Assert.InRange(v, 0f, 1f));
    }

    [Fact]
    public void Does_not_allocate_per_frame()
    {
        Play(Sine(440));
        var bands = new float[8];
        var chunk = new float[1600];
        long Allocated()
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++) { _a.Write(chunk, 2, _now); _a.Read(bands, _now += 0.016); }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        // The runtime itself can allocate on this thread while it recompiles; code that allocates would do so every time.
        Assert.Contains(0, Enumerable.Range(0, 5).Select(_ => Allocated()));
    }

    [Theory]
    [InlineData(1, 8000)] [InlineData(64, 8000)] [InlineData(5, 192_000)]
    public void Odd_configurations_work(int bands, int rate)
    {
        var a = new SpectrumAnalyzer(bands, rate);
        a.Write(new float[] { 1, -1, 1 }, 1, 0);
        a.Write([], 2, 0);
        a.Write(new float[9], 0, 0);
        var result = new float[bands];
        a.Read(result, 0);
        Assert.All(result, v => Assert.InRange(v, 0f, 1f));
    }
}
