using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Island.Core.Media;
using Island.Core.Platform;
using Island.Windows.Media.Interop;

namespace Island.Windows.Media;

/// <summary>
/// Live band levels of what the user hears. Prefers the sound of the playing app alone, then the default output
/// device; without either it is <see cref="SpectrumSource.Decorative"/> and gives no data. Audio is reduced to band
/// levels in memory; it is never stored. A thread and a stream exist only between Start and Stop.
/// </summary>
public sealed partial class SpectrumService(IMediaService media, ILog log) : ISpectrumService, IDisposable
{
    private const int SampleRate = 48_000, Channels = 2, Bands = 16;

    private readonly Lock _lock = new();
    private int _users;
    private volatile Run? _run;

    public SpectrumSource Source => _run?.Source ?? SpectrumSource.Decorative;
    public int BandCount => Bands;

    public void Start()
    {
        lock (_lock)
        {
            if (_users++ == 0) _run = new Run(media, log);
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            if (_users == 0 || --_users > 0) return;
            _run?.Stop();
            _run = null;
        }
    }

    public bool TryRead(Span<float> bands) => _run?.TryRead(bands) ?? false;

    public void Dispose()
    {
        lock (_lock)
        {
            _users = 0;
            _run?.Stop();
            _run = null;
        }
    }

    private static double Seconds => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

    /// <summary>One capture thread. It ends on its own after Stop, so stopping never blocks the UI.</summary>
    [GeneratedComClass]
    private sealed partial class Run : IMMNotificationClient
    {
        private const string Area = "spectrum";
        private readonly IMediaService _media;
        private readonly ILog _log;
        private readonly ManualResetEvent _stop = new(false);
        private readonly AutoResetEvent _retarget = new(false), _samples = new(false);
        private readonly Lock _gate = new();
        private readonly SpectrumAnalyzer _analyzer = new(Bands, SampleRate);
        private string? _seenSession;
        private bool _seenPlaying;
        private volatile bool _deviceChanged;
        private volatile SpectrumSource _source;

        public Run(IMediaService media, ILog log)
        {
            (_media, _log) = (media, log);
            var thread = new Thread(Main) { IsBackground = true, Name = "Island spectrum" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public SpectrumSource Source => _source;

        public void Stop() => _stop.Set();

        public bool TryRead(Span<float> bands)
        {
            if (_source == SpectrumSource.Decorative) { bands.Clear(); return false; }
            lock (_gate) _analyzer.Read(bands, Seconds);
            return true;
        }

        private void Main()
        {
            IMMDeviceEnumerator? enumerator = null;
            _media.Changed += OnMediaChanged;
            try
            {
                enumerator = CoreAudio.CreateEnumerator();
                Marshal.ThrowExceptionForHR(enumerator.RegisterEndpointNotificationCallback(this));
                Loop(enumerator);
            }
            catch (Exception ex) { _log.Error(Area, "Audio levels are not available", ex); }
            finally
            {
                _source = SpectrumSource.Decorative;
                _media.Changed -= OnMediaChanged;
                if (enumerator is not null)
                {
                    // Returns only after running callbacks have finished.
                    enumerator.UnregisterEndpointNotificationCallback(this);
                    ComRef.Release(enumerator);
                }
                // The events are left to their finalizers: Stop or a media callback may still be about to use them.
            }
        }

        private void Loop(IMMDeviceEnumerator enumerator)
        {
            var failures = 0;
            while (!_stop.WaitOne(0))
            {
                _deviceChanged = false;
                var target = FindPlayer();
                var (stream, source, failed) = Open(enumerator, target);
                if (stream is null)
                {
                    // Without a device, wait for one to appear. After an error, also try again on our own, ever more rarely.
                    var wait = failed ? TimeSpan.FromSeconds(Math.Min(60, 1 << Math.Min(failures++, 6))) : Timeout.InfiniteTimeSpan;
                    WaitHandle.WaitAny([_stop, _retarget], wait);
                    continue;
                }
                using (stream)
                {
                    lock (_gate) _analyzer.Reset();
                    _source = source;
                    _log.Info(Area, $"Reading levels from {source}");
                    var watch = Stopwatch.StartNew();
                    try { Pump(stream, target); }
                    catch (COMException ex) { _log.Info(Area, $"The audio stream ended (0x{ex.HResult:X8})"); } // device removed or format changed
                    finally { _source = SpectrumSource.Decorative; }
                    // A device that fails right after opening must not cause a busy loop.
                    failures = watch.Elapsed > TimeSpan.FromSeconds(5) ? 0 : failures + 1;
                    if (failures > 1) _stop.WaitOne(TimeSpan.FromMilliseconds(Math.Min(5000, 100 << Math.Min(failures, 6))));
                }
            }
        }

        private (CaptureStream? Stream, SpectrumSource Source, bool Failed) Open(IMMDeviceEnumerator enumerator, uint? target)
        {
            if (target is { } processId)
            {
                try
                {
                    return (new(ProcessLoopback.Open(processId, TimeSpan.FromSeconds(3)), _samples), SpectrumSource.ProcessLoopback, false);
                }
                catch (Exception ex) { _log.Info(Area, $"Per-app levels are not available ({ex.GetType().Name}, 0x{ex.HResult:X8})"); }
            }
            try
            {
                return CoreAudio.ActivateOnDefaultDevice<IAudioClient>(enumerator) is { } client
                    ? (new(client, _samples), SpectrumSource.SystemLoopback, false)
                    : (null, SpectrumSource.Decorative, false);
            }
            catch (Exception ex)
            {
                _log.Info(Area, $"System levels are not available ({ex.GetType().Name}, 0x{ex.HResult:X8})");
                return (null, SpectrumSource.Decorative, true);
            }
        }

        /// <summary>Returns when another source should be opened. Sleeps while nothing plays.</summary>
        private void Pump(CaptureStream stream, uint? target)
        {
            // Players open their audio stream shortly after they report that they play, so a change is checked twice.
            const double recheckSeconds = 1.5;
            double? checkAt = target is null ? Seconds + recheckSeconds : null;
            while (true)
            {
                var timeout = checkAt is { } at ? (int)Math.Max(0, (at - Seconds) * 1000) : Timeout.Infinite;
                var signal = WaitHandle.WaitAny([_stop, _retarget, _samples], timeout);
                if (signal == 0) return;
                if (signal == 2) lock (_gate) stream.Drain(_analyzer);
                if (signal != 1 && !(checkAt <= Seconds)) continue;
                checkAt = signal == 1 ? Seconds + recheckSeconds : null;
                if (_deviceChanged || FindPlayer() != target) return;
            }
        }

        private uint? FindPlayer()
        {
            if (_media.Current is not { } current) return null;
            try { return AppAudioSessions.Find(AppIdentity.AppIdOf(current.SessionId)) is [var first, ..] ? first.ProcessId : null; }
            catch (Exception ex)
            {
                _log.Info(Area, $"Audio sessions could not be read ({ex.GetType().Name})");
                return null;
            }
        }

        private void OnMediaChanged()
        {
            var (session, playing) = (_media.Current?.SessionId, _media.Current?.State == PlaybackState.Playing);
            if (session == _seenSession && (playing == _seenPlaying || !playing)) { _seenPlaying = playing; return; }
            (_seenSession, _seenPlaying) = (session, playing);
            _retarget.Set();
        }

        private void DeviceChanged()
        {
            _deviceChanged = true;
            _retarget.Set();
        }

        public int OnDefaultDeviceChanged(int flow, int role, nint id)
        {
            if (flow == CoreAudio.Render && role == CoreAudio.Multimedia) DeviceChanged();
            return 0;
        }

        public int OnDeviceStateChanged(nint id, uint state) => 0; // a lost device also ends the stream or changes the default
        public int OnDeviceAdded(nint id) => 0;
        public int OnDeviceRemoved(nint id) => 0;
        public int OnPropertyValueChanged(nint id, PropertyKey key) => 0;
    }

    /// <summary>A started loopback stream. Takes ownership of the client.</summary>
    private sealed unsafe class CaptureStream : IDisposable
    {
        private readonly IAudioClient _client;
        private readonly IAudioCaptureClient? _capture;

        public CaptureStream(IAudioClient client, AutoResetEvent ready)
        {
            _client = client;
            try
            {
                var format = WaveFormat.Float(SampleRate, Channels);
                const uint flags = CoreAudio.StreamLoopback | CoreAudio.StreamEventCallback
                    | CoreAudio.StreamAutoConvertPcm | CoreAudio.StreamDefaultQuality;
                Marshal.ThrowExceptionForHR(client.Initialize(0 /* shared */, flags, 0, 0, &format, null));
                Marshal.ThrowExceptionForHR(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
                Marshal.ThrowExceptionForHR(client.GetService(typeof(IAudioCaptureClient).GUID, out var service));
                _capture = ComRef.Take<IAudioCaptureClient>(service);
                Marshal.ThrowExceptionForHR(client.Start());
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Drain(SpectrumAnalyzer analyzer)
        {
            while (true)
            {
                Marshal.ThrowExceptionForHR(_capture!.GetNextPacketSize(out var waiting));
                if (waiting == 0) return;
                Marshal.ThrowExceptionForHR(_capture.GetBuffer(out var data, out var frames, out var flags, null, null));
                // Silent packets are not written: the analyzer falls to zero by itself when nothing arrives.
                if ((flags & CoreAudio.BufferSilent) == 0 && frames > 0)
                    analyzer.Write(new ReadOnlySpan<float>(data, checked((int)frames * Channels)), Channels, Seconds);
                Marshal.ThrowExceptionForHR(_capture.ReleaseBuffer(frames));
            }
        }

        public void Dispose()
        {
            _client.Stop();
            ComRef.Release(_capture);
            ComRef.Release(_client);
        }
    }
}
