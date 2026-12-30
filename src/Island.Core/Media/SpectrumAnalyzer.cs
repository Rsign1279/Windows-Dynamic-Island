namespace Island.Core.Media;

/// <summary>
/// Smoothed, logarithmic band levels from a live audio stream. Holds only the latest fraction of a second of mono
/// audio, in memory. Not thread-safe; does not allocate after construction. Times are seconds on any steady clock.
/// </summary>
public sealed class SpectrumAnalyzer
{
    private const int Size = 2048; // 43 ms at 48 kHz; 23 Hz per bin
    private const float LowHz = 60, HighHz = 12_000;
    private const float FloorDb = -58, CeilingDb = -14;
    private const float TiltDbPerOctave = 3f; // music loses about this much per octave
    private const double AttackSeconds = 0.025, ReleaseSeconds = 0.16;
    private const double StaleSeconds = 0.12; // loopback delivers nothing at all while nothing plays

    private readonly float[] _history = new float[Size];
    private readonly float[] _re = new float[Size], _im = new float[Size];
    private readonly float[] _window = new float[Size], _cos = new float[Size / 2], _sin = new float[Size / 2];
    private readonly int[] _reversed = new int[Size];
    private readonly (int From, int To)[] _bands;
    private readonly float[] _tilt, _levels;
    private int _write;
    private double _lastWrite = double.NegativeInfinity, _lastRead = double.NaN;

    public SpectrumAnalyzer(int bandCount, int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bandCount);
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 8000);
        for (var i = 0; i < Size; i++)
        {
            _window[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / Size);
            _reversed[i] = (int)(ReverseBits((uint)i) >> (32 - int.Log2(Size)));
        }
        for (var i = 0; i < Size / 2; i++) (_sin[i], _cos[i]) = MathF.SinCos(-2 * MathF.PI * i / Size);

        _bands = new (int, int)[bandCount];
        _tilt = new float[bandCount];
        _levels = new float[bandCount];
        var top = Math.Min(HighHz, sampleRate * 0.45f);
        for (int b = 0, from = Bin(LowHz); b < bandCount; b++)
        {
            var to = Math.Max(from + 1, Bin(LowHz * MathF.Pow(top / LowHz, (b + 1f) / bandCount)));
            _bands[b] = (from, Math.Min(to, Size / 2));
            _tilt[b] = TiltDbPerOctave * MathF.Log2((from + to) * 0.5f * sampleRate / Size / 1000);
            from = Math.Min(to, Size / 2 - 1);
        }
        int Bin(float hz) => Math.Max(1, (int)(hz * Size / sampleRate));
    }

    public int BandCount => _bands.Length;

    /// <summary>Adds interleaved samples in the range -1 to 1.</summary>
    public void Write(ReadOnlySpan<float> interleaved, int channels, double now)
    {
        if (channels <= 0) return;
        var frames = interleaved.Length / channels;
        for (var f = Math.Max(0, frames - Size); f < frames; f++)
        {
            float sum = 0;
            for (var c = 0; c < channels; c++) sum += interleaved[f * channels + c];
            sum /= channels;
            _history[_write] = float.IsFinite(sum) ? Math.Clamp(sum, -4, 4) : 0;
            _write = (_write + 1) % Size;
        }
        if (frames > 0) _lastWrite = now;
    }

    /// <summary>Moves the levels towards the current audio and copies them. Extra elements are set to zero.</summary>
    public void Read(Span<float> bands, double now)
    {
        var elapsed = double.IsNaN(_lastRead) ? 0.016 : Math.Clamp(now - _lastRead, 0, 0.25);
        _lastRead = now;
        var live = now - _lastWrite <= StaleSeconds;
        if (live) Transform();

        var attack = (float)(1 - Math.Exp(-elapsed / AttackSeconds));
        var release = (float)(1 - Math.Exp(-elapsed / ReleaseSeconds));
        for (var b = 0; b < _bands.Length; b++)
        {
            var target = live ? Level(b) : 0;
            var level = _levels[b] + (target - _levels[b]) * (target > _levels[b] ? attack : release);
            _levels[b] = level < 0.002f && target == 0 ? 0 : level;
        }
        var count = Math.Min(bands.Length, _levels.Length);
        _levels.AsSpan(0, count).CopyTo(bands);
        bands[count..].Clear();
    }

    public void Reset()
    {
        Array.Clear(_history);
        Array.Clear(_levels);
        _lastWrite = double.NegativeInfinity;
        _lastRead = double.NaN;
    }

    private float Level(int band)
    {
        var (from, to) = _bands[band];
        float peak = 0;
        for (var i = from; i < to; i++) peak = Math.Max(peak, _re[i] * _re[i] + _im[i] * _im[i]);
        if (peak <= 0) return 0;
        const float normalize = 4f / Size; // full-scale sine reads 0 dB through a Hann window
        var db = 10 * MathF.Log10(peak * normalize * normalize) + _tilt[band];
        return Math.Clamp((db - FloorDb) / (CeilingDb - FloorDb), 0, 1);
    }

    /// <summary>In-place radix-2 FFT of the windowed history.</summary>
    private void Transform()
    {
        for (var i = 0; i < Size; i++)
        {
            _re[_reversed[i]] = _history[(_write + i) % Size] * _window[i];
        }
        Array.Clear(_im);
        for (var half = 1; half < Size; half *= 2)
        {
            var step = Size / (2 * half);
            for (var start = 0; start < Size; start += 2 * half)
            {
                for (var k = 0; k < half; k++)
                {
                    int a = start + k, b = a + half;
                    float c = _cos[k * step], s = _sin[k * step];
                    var re = _re[b] * c - _im[b] * s;
                    var im = _re[b] * s + _im[b] * c;
                    (_re[b], _im[b]) = (_re[a] - re, _im[a] - im);
                    _re[a] += re;
                    _im[a] += im;
                }
            }
        }
    }

    private static uint ReverseBits(uint v)
    {
        uint r = 0;
        for (var i = 0; i < 32; i++, v >>= 1) r = r << 1 | v & 1;
        return r;
    }
}
