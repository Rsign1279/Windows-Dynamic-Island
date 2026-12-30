using System.Diagnostics;
using System.Runtime.InteropServices;
using Island.Core.Media;
using Island.Core.Platform;
using Island.Windows.Media;
using Island.Windows.Media.Interop;
using Xunit.Abstractions;

namespace Island.Windows.Tests.Media;

[Collection("media")]
public sealed class SpectrumServiceTests(ITestOutputHelper output)
{
    private sealed class NoMedia : IMediaService
    {
        public MediaSnapshot? Current => null;
        public IReadOnlyList<MediaSessionInfo> Sessions => [];
        public string? PinnedSessionId { get; set; }
        public event Action? Changed { add { } remove { } }
        public Task<bool> PlayPauseAsync() => Task.FromResult(false);
        public Task<bool> NextAsync() => Task.FromResult(false);
        public Task<bool> PreviousAsync() => Task.FromResult(false);
        public Task<bool> SeekAsync(TimeSpan position) => Task.FromResult(false);
        public double? GetVolume() => null;
        public bool SetVolume(double volume) => false;
    }

    private static bool HasOutputDevice()
    {
        var enumerator = CoreAudio.CreateEnumerator();
        try
        {
            var hr = enumerator.GetDefaultAudioEndpoint(CoreAudio.Render, CoreAudio.Multimedia, out var device);
            if (hr < 0) return false;
            Marshal.Release(device);
            return true;
        }
        catch (COMException) { return false; }
        finally { ComRef.Release(enumerator); }
    }

    [Fact]
    public async Task Says_honestly_whether_there_is_audio()
    {
        using var spectrum = new SpectrumService(new NoMedia(), NullLog.Instance);
        var bands = new float[spectrum.BandCount];
        Assert.Equal(SpectrumSource.Decorative, spectrum.Source);
        Assert.False(spectrum.TryRead(bands));

        spectrum.Start();
        var device = HasOutputDevice();
        output.WriteLine($"Output device: {device}");
        if (device)
        {
            await Wait.UntilAsync(() => spectrum.Source == SpectrumSource.SystemLoopback, () => $"Source: {spectrum.Source}");
            Assert.True(spectrum.TryRead(bands));
        }
        else
        {
            await Task.Delay(1000);
            Assert.Equal(SpectrumSource.Decorative, spectrum.Source);
            Assert.False(spectrum.TryRead(bands));
        }
        Assert.All(bands, b => Assert.InRange(b, 0f, 1f));
        spectrum.Stop();
        Assert.Equal(SpectrumSource.Decorative, spectrum.Source);
        Assert.False(spectrum.TryRead(bands));
    }

    [Fact]
    public void Start_and_stop_are_counted_and_never_block()
    {
        using var spectrum = new SpectrumService(new NoMedia(), NullLog.Instance);
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 20; i++) { spectrum.Start(); spectrum.Start(); spectrum.Stop(); spectrum.Stop(); }
        spectrum.Stop(); // one too many is ignored
        Assert.True(watch.ElapsedMilliseconds < 2000, $"{watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Process_loopback_activation_answers()
    {
        // Proves the hand-written activation parameters and callback: Windows returns a client or an error, in time.
        try
        {
            ComRef.Release(ProcessLoopback.Open((uint)Environment.ProcessId, TimeSpan.FromSeconds(10)));
            output.WriteLine("Activated.");
        }
        catch (Exception ex) when (ex is not (TimeoutException or InvalidCastException or NullReferenceException))
        {
            output.WriteLine($"Refused: 0x{ex.HResult:X8} {ex.Message}");
            Assert.False(HasOutputDevice(), ex.ToString());
        }
    }

    [Fact]
    public async Task Tone_of_the_test_player_is_seen_alone_when_there_is_a_device()
    {
        if (!HasOutputDevice()) { output.WriteLine("No output device: only the fallback above can be checked here."); return; }
        using var media = new MediaService(NullLog.Instance) { PinnedSessionId = TestPlayer.AppId };
        using var player = new TestPlayer("--tone");
        await Wait.UntilAsync(() => media.Current is { SessionId: TestPlayer.AppId, State: PlaybackState.Playing }, () => player.Output);
        using var spectrum = new SpectrumService(media, NullLog.Instance);
        spectrum.Start();
        var bands = new float[spectrum.BandCount];
        await Wait.UntilAsync(() => spectrum.Source == SpectrumSource.ProcessLoopback && spectrum.TryRead(bands) && bands.Max() > 0.2f,
            () => $"Source {spectrum.Source}, peak {bands.Max()}");
    }
}
