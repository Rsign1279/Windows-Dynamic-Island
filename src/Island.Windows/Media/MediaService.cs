using System.Collections.Concurrent;
using Island.Core.Media;
using Island.Core.Platform;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace Island.Windows.Media;

/// <summary>
/// The media sessions Windows knows about. Event driven: callbacks only mark what changed, and one worker reads it
/// and owns all state, so calls into other apps can never block a caller or interleave.
/// </summary>
public sealed class MediaService : IMediaService, IDisposable
{
    private const string Area = "media";
    private static readonly bool Old = Environment.GetEnvironmentVariable("ISLAND_MEDIA_OLD") == "1";
    private void Trace(string what) => _log.Info(Area, $"{Environment.TickCount64 % 1000000} {what}");
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ArtworkTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AudioRecheck = TimeSpan.FromSeconds(1.5);
    /// <summary>No deadline is further away than this. One that seems to be means the clock was set back.</summary>
    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(1);

    [Flags]
    private enum Dirty { None = 0, Sessions = 1, Playback = 2, Properties = 4, Audio = 8, Pin = 16 }

    /// <summary>The session being followed. Results of asynchronous reads for an older binding are dropped.</summary>
    private sealed record Binding(Session Session, string Id, string AppId, string AppName);
    private sealed record Metadata(string? Title, string? Artist, string? Album);

    private readonly ILog _log;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly ConcurrentQueue<Action> _inbox = new();
    private int _dirty;

    // Owned by the worker.
    private readonly TrackCoordinator _tracks = new();
    private readonly ArtworkCache _artwork = new();
    private readonly Dictionary<string, string> _names = [];
    private Manager? _manager;
    private Metadata? _metadata;
    private CancellationTokenSource? _artworkLoad;
    private bool _readingProperties, _readPropertiesAgain, _findingAudio;
    private PlaybackState _lastState;
    private DateTimeOffset? _audioCheckAt, _retryAt, _readAgainAt;
    private int _failures, _readFailures, _audioRetries;
    private (string? Key, int Count) _artworkFailures;

    // Written by the worker, read anywhere.
    private volatile Binding? _binding;
    private volatile MediaSnapshot? _current;
    private volatile IReadOnlyList<MediaSessionInfo> _sessions = [];
    private volatile IReadOnlyList<AppAudio> _audio = [];
    private volatile string? _pinned;
    private volatile bool _toggleOnly;
    private long _timelineStart;
    private volatile int _direction;

    public MediaService(ILog log)
    {
        _log = log;
        _ = Task.Run(RunAsync);
    }

    public MediaSnapshot? Current => _current;
    public NavigationDirection Direction => (NavigationDirection)_direction;
    public IReadOnlyList<MediaSessionInfo> Sessions => _sessions;
    public event Action? Changed;

    public string? PinnedSessionId
    {
        get => _pinned;
        set { _pinned = value; Mark(Dirty.Pin); }
    }

    public Task<bool> PlayPauseAsync()
    {
        var playing = _current?.State == PlaybackState.Playing;
        return CommandAsync(s => _toggleOnly ? s.TryTogglePlayPauseAsync() : playing ? s.TryPauseAsync() : s.TryPlayAsync());
    }

    public Task<bool> NextAsync() => SkipAsync(NavigationDirection.Next, s => s.TrySkipNextAsync());
    public Task<bool> PreviousAsync() => SkipAsync(NavigationDirection.Previous, s => s.TrySkipPreviousAsync());

    public async Task<bool> SeekAsync(TimeSpan position)
    {
        if (_current is not { Duration: { } duration }) return false;
        position = position < TimeSpan.Zero ? TimeSpan.Zero : position > duration ? duration : position;
        var ticks = position.Ticks + Interlocked.Read(ref _timelineStart);
        if (!await CommandAsync(s => s.TryChangePlaybackPositionAsync(ticks)).ConfigureAwait(false)) return false;
        Post(() => _tracks.NoteSeek(position, DateTimeOffset.UtcNow));
        return true;
    }

    public double? GetVolume()
    {
        if (_audio is not [var first, ..]) return null;
        try { if (first.Volume.GetMasterVolume(out var level) >= 0) return Math.Clamp(level, 0, 1); }
        catch (Exception ex) { _log.Error(Area, "Reading the app volume failed", ex); }
        Mark(Dirty.Audio); // the device or the app went away
        return null;
    }

    public bool SetVolume(double volume)
    {
        if (!double.IsFinite(volume)) return false;
        var done = false;
        foreach (var session in _audio)
        {
            try { done |= session.Volume.SetMasterVolume((float)Math.Clamp(volume, 0, 1), 0) >= 0; }
            catch (Exception ex) { _log.Error(Area, "Setting the app volume failed", ex); }
        }
        if (!done) Mark(Dirty.Audio);
        return done;
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        _stop.Cancel();
        _wake.Release();
    }

    private Task<bool> SkipAsync(NavigationDirection direction, Func<Session, IAsyncOperation<bool>> command)
    {
        // Noted first: the new track can be reported before the command returns.
        Post(() => _tracks.NoteCommand(direction, DateTimeOffset.UtcNow));
        return CommandAsync(command);
    }

    private async Task<bool> CommandAsync(Func<Session, IAsyncOperation<bool>> command)
    {
        if (_binding is not { } binding) return false;
        try { return await command(binding.Session).AsTask().WaitAsync(CallTimeout, _stop.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            _log.Error(Area, "A media command failed", ex);
            Mark(Dirty.Sessions);
            return false;
        }
    }

    private void Mark(Dirty what)
    {
        Interlocked.Or(ref _dirty, (int)what);
        if (_wake.CurrentCount == 0) _wake.Release();
    }

    private void Post(Action action)
    {
        _inbox.Enqueue(action);
        if (_wake.CurrentCount == 0) _wake.Release();
    }

    private async Task RunAsync()
    {
        try
        {
            if (!await ConnectAsync().ConfigureAwait(false)) return;
            while (!_stop.IsCancellationRequested)
            {
                Step();
                await _wake.WaitAsync(UntilNextDeadline(), _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _log.Error(Area, "The media worker stopped", ex); }
        finally
        {
            Bind(null);
            if (_manager is { } manager)
            {
                manager.SessionsChanged -= OnSessionsChanged;
                manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            }
        }
    }

    private async Task<bool> ConnectAsync()
    {
        foreach (var delay in (int[])[0, 2, 10, 60])
        {
            await Task.Delay(TimeSpan.FromSeconds(delay), _stop.Token).ConfigureAwait(false);
            try
            {
                _manager = await Manager.RequestAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10), _stop.Token).ConfigureAwait(false);
                _manager.SessionsChanged += OnSessionsChanged;
                _manager.CurrentSessionChanged += OnCurrentSessionChanged;
                Mark(Dirty.Sessions);
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.Error(Area, "Windows media sessions are not available", ex); }
        }
        return false;
    }

    private void OnSessionsChanged(Manager sender, SessionsChangedEventArgs args) => Mark(Dirty.Sessions);
    private void OnCurrentSessionChanged(Manager sender, CurrentSessionChangedEventArgs args) => Mark(Dirty.Sessions);
    private void OnPlaybackChanged(Session sender, PlaybackInfoChangedEventArgs args) => Mark(Dirty.Playback);
    private void OnTimelineChanged(Session sender, TimelinePropertiesChangedEventArgs args) => Mark(Dirty.Playback);
    private void OnPropertiesChanged(Session sender, MediaPropertiesChangedEventArgs args)
    { Trace("event: properties"); Mark(Dirty.Properties);
    }

    private TimeSpan UntilNextDeadline()
    {
        DateTimeOffset? next = null;
        foreach (var at in (DateTimeOffset?[])[_tracks.Deadline, _audioCheckAt, _retryAt, _readAgainAt])
            if (at is not null && (next is null || at < next)) next = at;
        if (next is null) return Timeout.InfiniteTimeSpan;
        var wait = next.Value - DateTimeOffset.UtcNow;
        return wait <= TimeSpan.Zero ? TimeSpan.Zero : wait < LongestWait ? wait : LongestWait;
    }

    private static bool IsDue(DateTimeOffset? at, DateTimeOffset now) => at is { } t && (t <= now || t - now > LongestWait);

    /// <summary>Handles everything that happened since the last step, then publishes at most once.</summary>
    private void Step()
    {
        var sessions = _sessions;
        var now = DateTimeOffset.UtcNow;
        var dirty = (Dirty)Interlocked.Exchange(ref _dirty, 0);
        if (IsDue(_retryAt, now)) { _retryAt = null; dirty |= Dirty.Sessions; }
        if (IsDue(_audioCheckAt, now)) { _audioCheckAt = null; dirty |= Dirty.Audio; }
        if (IsDue(_readAgainAt, now)) { _readAgainAt = null; dirty |= Dirty.Properties; }
        try
        {
            while (_inbox.TryDequeue(out var action)) action();
            if ((dirty & (Dirty.Sessions | Dirty.Pin)) != 0 && RefreshSessions(rebind: (dirty & Dirty.Sessions) != 0))
                dirty |= Dirty.Playback | Dirty.Properties | Dirty.Audio;
            if ((dirty & Dirty.Properties) != 0) ReadProperties();
            if ((dirty & Dirty.Playback) != 0) Report();
        }
        catch (Exception ex)
        {
            // The session can vanish between any two calls. Windows then reports a new list; look again in case it does not.
            _log.Error(Area, "Reading a media session failed", ex);
            Bind(null);
            if (++_failures <= 3) _retryAt = now + TimeSpan.FromSeconds(_failures);
            Mark(Dirty.None); // for whatever is still in the inbox
        }
        if ((dirty & Dirty.Audio) != 0) FindAudio();
        _tracks.Tick(DateTimeOffset.UtcNow);
        Publish(!ReferenceEquals(sessions, _sessions));
    }

    private bool RefreshSessions(bool rebind)
    {
        var list = new List<(Session Session, MediaSessionInfo Info, string AppId)>();
        var systemCurrent = _manager!.GetCurrentSession()?.SourceAppUserModelId;
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var session in _manager.GetSessions())
        {
            try
            {
                var appId = session.SourceAppUserModelId ?? "";
                var ordinal = seen[appId] = seen.GetValueOrDefault(appId) + 1;
                var id = AppIdentity.SessionId(appId, ordinal);
                list.Add((session, new(id, NameOf(appId), ordinal == 1 && appId == systemCurrent), appId));
            }
            catch (Exception ex) { _log.Error(Area, "Skipped a media session", ex); }
        }

        var infos = list.ConvertAll(s => s.Info);
        if (!infos.SequenceEqual(_sessions)) _sessions = infos;

        var index = infos.FindIndex(i => i.Id == _pinned);
        if (index < 0) index = infos.FindIndex(i => i.IsSystemCurrent);
        if (index < 0) index = list.FindIndex(s => IsPlaying(s.Session));
        if (index < 0 && list.Count > 0) index = 0;
        var chosen = index < 0 ? null : new Binding(list[index].Session, infos[index].Id, list[index].AppId, infos[index].AppName);
        // An app that restarts gets a new session under the same id, so a changed list always means binding again.
        if (chosen?.Id == _binding?.Id && !rebind) return false;
        Bind(chosen);
        return chosen is not null;
    }

    private static bool IsPlaying(Session session)
    {
        try { return session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
        catch (Exception) { return false; }
    }

    private string NameOf(string appId)
    {
        if (_names.TryGetValue(appId, out var name)) return name;
        string? shell = null;
        try { shell = ShellNames.ForApp(appId); }
        catch (Exception ex) { _log.Error(Area, "Looking up an app name failed", ex); }
        if (_names.Count >= 64) _names.Clear();
        return _names[appId] = string.IsNullOrWhiteSpace(shell) ? AppIdentity.FallbackName(appId) : shell.Length > 60 ? shell[..60] : shell;
    }

    private void Bind(Binding? next)
    {
        var old = _binding;
        if (old is not null)
        {
            try
            {
                old.Session.MediaPropertiesChanged -= OnPropertiesChanged;
                old.Session.PlaybackInfoChanged -= OnPlaybackChanged;
                old.Session.TimelinePropertiesChanged -= OnTimelineChanged;
            }
            catch (Exception ex) { _log.Error(Area, "Leaving a media session failed", ex); }
        }
        Trace($"bind {next?.Id}");
        if (old?.Id != next?.Id)
        {
            _metadata = null;
            _audio = [];
            _lastState = PlaybackState.None;
        }
        _binding = next;
        _readingProperties = _readPropertiesAgain = false;
        (_readAgainAt, _readFailures) = (null, 0);
        if (next is null)
        {
            _artworkLoad?.Cancel();
            _tracks.Update(null, DateTimeOffset.UtcNow);
            return;
        }
        next.Session.MediaPropertiesChanged += OnPropertiesChanged;
        next.Session.PlaybackInfoChanged += OnPlaybackChanged;
        next.Session.TimelinePropertiesChanged += OnTimelineChanged;
    }

    /// <summary>One read at a time: a player that reports changes faster than they can be read still gets through.</summary>
    private async void ReadProperties()
    {
        if (_binding is not { } binding) return;
        if (_readingProperties) { _readPropertiesAgain = true; return; }
        _readingProperties = true;
        Metadata metadata = new(null, null, null);
        IRandomAccessStreamReference? thumbnail = null;
        var failed = false;
        try
        {
            if (await binding.Session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(CallTimeout, _stop.Token).ConfigureAwait(false) is { } p)
            {
                metadata = new(p.Title, p.Artist is { Length: > 0 } artist ? artist : p.AlbumArtist, p.AlbumTitle);
                thumbnail = p.Thumbnail;
            }
        }
        catch (OperationCanceledException) when (Old || _stop.IsCancellationRequested) { Trace("read canceled"); return; }
        catch (Exception ex) // also when the player cancels: without an answer here, nothing would ever be read again
        {
            failed = true;
            _log.Error(Area, "Reading track details failed", ex);
        }

        Trace($"read {(failed ? "FAILED" : "ok")} title={metadata.Title ?? "-"} picture={thumbnail is not null}");
        Post(() =>
        {
            if (!ReferenceEquals(binding, _binding)) { Trace("read dropped, other binding"); return; }
            _readingProperties = false;
            // Players fail this now and then while skipping. No event follows, so ask again and keep the title until then.
            _readFailures = failed ? _readFailures + 1 : 0;
            if (_readFailures is > 0 and <= 3)
            {
                if (_readPropertiesAgain) { (_readPropertiesAgain, _readFailures) = (false, 0); ReadProperties(); } // a new track, a new chance
                else _readAgainAt = DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(250 * _readFailures);
                return;
            }
            _metadata = metadata;
            Report();
            LoadArtwork(thumbnail);
            if (_readPropertiesAgain) { _readPropertiesAgain = false; ReadProperties(); }
        });
    }

    private async void LoadArtwork(IRandomAccessStreamReference? thumbnail)
    {
        _artworkLoad?.Cancel();
        if (_tracks.LatestKey is not { } key) return;
        if (thumbnail is null)
        {
            _tracks.SetArtwork(key, null, DateTimeOffset.UtcNow);
            if (!Old) AskForArtworkAgain(key);
            return;
        }
        // Not linked to _stop: that would keep every one of these alive until exit. Unbinding at the end cancels the last.
        var cancel = _artworkLoad = new CancellationTokenSource();
        try
        {
            Artwork? artwork = null;
            // With a time limit as well: the stream belongs to another process, which may ignore the cancellation.
            try { artwork = await ArtworkReader.ReadAsync(thumbnail, _artwork, cancel.Token).WaitAsync(ArtworkTimeout, cancel.Token).ConfigureAwait(false); }
            catch (Exception ex) when (Old ? ex is not OperationCanceledException : !cancel.IsCancellationRequested) // the player can cancel as well, and that is a failure
            {
                cancel.Cancel(); // after the time limit it could still be reading
                _log.Error(Area, "Reading the artwork failed", ex);
            }
            Post(() =>
            {
                Trace($"picture {(artwork is null ? "EMPTY" : "ok")} for {key}");
                _tracks.SetArtwork(key, artwork, DateTimeOffset.UtcNow);
                if (artwork is null && key == _tracks.LatestKey) AskForArtworkAgain(key);
            });
        }
        catch (OperationCanceledException) { Trace($"picture canceled, by us {cancel.IsCancellationRequested}"); } // a newer picture is being read
    }

    /// <summary>
    /// While skipping, a player can close the picture before it was read, or Windows can report the title without it, and no
    /// event follows. So ask again, but only a few times: many tracks have no picture.
    /// </summary>
    private void AskForArtworkAgain(string key)
    {
        _artworkFailures = _artworkFailures.Key == key ? (key, _artworkFailures.Count + 1) : (key, 1);
        if (_artworkFailures.Count <= 3) _readAgainAt = DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(250 * _artworkFailures.Count);
    }

    private void Report()
    {
        if (_binding is not { } binding || _metadata is not { } metadata) return;
        var playback = binding.Session.GetPlaybackInfo();
        var timeline = binding.Session.GetTimelineProperties();
        var state = playback?.PlaybackStatus switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => PlaybackState.Playing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => PlaybackState.Paused,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing => PlaybackState.Changing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened => PlaybackState.Stopped,
            _ => PlaybackState.None,
        };
        TimeSpan? position = null, duration = null;
        if (timeline is not null)
        {
            (position, duration) = PlaybackClock.Normalize(timeline.StartTime, timeline.EndTime, timeline.Position);
            Interlocked.Exchange(ref _timelineStart, timeline.StartTime.Ticks);
        }

        var commands = MediaCommands.None;
        if (playback?.Controls is { } c)
        {
            _toggleOnly = c.IsPlayPauseToggleEnabled && !(state == PlaybackState.Playing ? c.IsPauseEnabled : c.IsPlayEnabled);
            if (c.IsPlayEnabled || c.IsPlayPauseToggleEnabled) commands |= MediaCommands.Play;
            if (c.IsPauseEnabled || c.IsPlayPauseToggleEnabled) commands |= MediaCommands.Pause;
            if (c.IsNextEnabled) commands |= MediaCommands.Next;
            if (c.IsPreviousEnabled) commands |= MediaCommands.Previous;
            if (c.IsPlaybackPositionEnabled && duration is not null) commands |= MediaCommands.Seek;
        }
        if (_audio.Count > 0) commands |= MediaCommands.Volume;

        if (state == PlaybackState.Playing && _lastState != PlaybackState.Playing)
        {
            _audioRetries = 1;
            Mark(Dirty.Audio);
        }
        _lastState = state;
        _tracks.Update(new(binding.Id, binding.AppName, metadata.Title, metadata.Artist, metadata.Album, state, commands,
            position, duration, timeline?.LastUpdatedTime ?? DateTimeOffset.MinValue, playback?.PlaybackRate ?? 1), DateTimeOffset.UtcNow);
        _failures = 0;
    }

    private async void FindAudio()
    {
        if (_findingAudio || _binding is not { } binding) return;
        _findingAudio = true;
        IReadOnlyList<AppAudio> found = [];
        try { found = await Task.Run(() => AppAudioSessions.Find(binding.AppId)).ConfigureAwait(false); }
        catch (Exception ex) { _log.Info(Area, $"App volume is not available ({ex.GetType().Name})"); }
        Post(() =>
        {
            _findingAudio = false;
            if (binding.Id != _binding?.Id) { Mark(Dirty.Audio); return; }
            var before = _audio.Count > 0;
            _audio = found;
            if (before != found.Count > 0) Mark(Dirty.Playback);
            // Players open their audio stream a moment after they report that they play. Look once more, not forever.
            if (found.Count == 0 && _audioRetries-- > 0) _audioCheckAt = DateTimeOffset.UtcNow + AudioRecheck;
        });
    }

    private void Publish(bool sessionsChanged)
    {
        var snapshot = _tracks.Current;
        if (snapshot == _current && !sessionsChanged) return;
        _direction = (int)_tracks.Direction;
        _current = snapshot;
        try { Changed?.Invoke(); }
        catch (Exception ex) { _log.Error(Area, "A media listener failed", ex); }
    }
}
