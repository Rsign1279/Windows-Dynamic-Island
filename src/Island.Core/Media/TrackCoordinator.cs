namespace Island.Core.Media;

/// <summary>What the platform reports for the active session at one moment. Strings are raw and untrusted.</summary>
public sealed record SessionReport(
    string SessionId,
    string AppName,
    string? Title,
    string? Artist,
    string? Album,
    PlaybackState State,
    MediaCommands Commands,
    TimeSpan? Position,
    TimeSpan? Duration,
    DateTimeOffset PositionAt,
    double PlaybackRate);

/// <summary>
/// Turns raw reports, which arrive in any order, into consistent snapshots. Players clear their metadata between
/// tracks, send artwork long after the title, and report the old position for the new track; none of that should
/// reach the screen. Pure logic: the caller supplies the time and calls <see cref="Tick"/> at <see cref="Deadline"/>.
/// Not thread-safe. Methods return true when <see cref="Current"/> changed.
/// </summary>
public sealed class TrackCoordinator
{
    /// <summary>How long missing metadata is assumed to be a gap between tracks.</summary>
    public static readonly TimeSpan BlankGrace = TimeSpan.FromMilliseconds(1200);
    /// <summary>How long a new track waits for its artwork, so that both change in one transition.</summary>
    public static readonly TimeSpan ArtworkWait = TimeSpan.FromMilliseconds(150);
    /// <summary>Shortest time between two track changes on screen. A burst of skips ends on its last track.</summary>
    public static readonly TimeSpan MinTrackInterval = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan ClockSlack = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CommandWindow = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SeekWindow = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StalePosition = TimeSpan.FromSeconds(3);

    private sealed class Track
    {
        public required string Key, SessionId;
        public string? Title, Artist, Album;
        public Artwork? Artwork;
        public bool ArtworkKnown;
        /// <summary>The previous track's picture, unless both are from one album. Players repeat it with the new title.</summary>
        public string? OldPicture;
        public DateTimeOffset WaitingSince, NotBefore;
        public DateTimeOffset? StaleTimeline;
        public bool IsBlank => Title is null && Artist is null && Album is null;
    }

    private SessionReport? _report;
    private Track? _shown, _next;
    private DateTimeOffset _shownAt = DateTimeOffset.MinValue;
    private DateTimeOffset? _blankSince;
    private (NavigationDirection Direction, DateTimeOffset At)? _command;
    private (TimeSpan Position, DateTimeOffset At)? _seek;
    private long _counter;

    public MediaSnapshot? Current { get; private set; }
    public NavigationDirection Direction { get; private set; }

    /// <summary>Key of the newest track, shown or not. Artwork is loaded for this one.</summary>
    public string? LatestKey => (_next ?? _shown)?.Key;

    /// <summary>When <see cref="Tick"/> has something to do; null when nothing is pending.</summary>
    public DateTimeOffset? Deadline { get; private set; }

    /// <summary>The user asked for the next or previous track through any of our controls.</summary>
    public void NoteCommand(NavigationDirection direction, DateTimeOffset now) => _command = (direction, now);

    /// <summary>The app accepted a seek. Its own reports lag behind, so the new position is used until they catch up.</summary>
    public bool NoteSeek(TimeSpan position, DateTimeOffset now)
    {
        _seek = (position, now);
        return Advance(now);
    }

    /// <summary>Null when there is no session.</summary>
    public bool Update(SessionReport? report, DateTimeOffset now)
    {
        if (report is null)
        {
            _report = null; _shown = _next = null; _blankSince = null; _seek = null; Deadline = null;
            if (Current is null) return false;
            Current = null;
            return true;
        }

        report = report with
        {
            Title = TextRules.Clean(report.Title), Artist = TextRules.Clean(report.Artist), Album = TextRules.Clean(report.Album),
        };
        var previous = _report;
        _report = report;
        if (previous?.SessionId != report.SessionId) (previous, _seek, _blankSince) = (null, null, null);
        Identify(report, previous, now);
        return Advance(now);
    }

    /// <summary>
    /// Artwork finished loading for a track; null when it has none. Ignored unless that track is still current.
    /// </summary>
    public bool SetArtwork(string trackKey, Artwork? artwork, DateTimeOffset now)
    {
        var track = _next?.Key == trackKey ? _next : _shown?.Key == trackKey ? _shown : null;
        if (track is null) return false;
        // A later report without a picture does not remove it, except one that was only left over from the previous track.
        if (artwork is not null || track.Artwork?.Hash == track.OldPicture) track.Artwork = artwork;
        track.ArtworkKnown = true;
        return Advance(now);
    }

    public bool Tick(DateTimeOffset now) => _report is not null && Advance(now);

    private void Identify(SessionReport report, SessionReport? previous, DateTimeOffset now)
    {
        var latest = _next ?? _shown;
        if (report is { Title: null, Artist: null, Album: null })
        {
            _blankSince ??= now;
            if (latest is not { IsBlank: true } || latest.SessionId != report.SessionId)
            {
                _next = NewTrack(report, previous, now);
                _next.NotBefore = _blankSince.Value + BlankGrace;
            }
            return;
        }

        _blankSince = null;
        if (_shown is not null && SameTrack(_shown, report)) { _next = null; Fill(_shown, report); }
        else if (_next is not null && SameTrack(_next, report)) { Fill(_next, report); _next.NotBefore = now; }
        else _next = NewTrack(report, previous, now);
    }

    private Track NewTrack(SessionReport report, SessionReport? previous, DateTimeOffset now) => new()
    {
        Key = $"{report.SessionId}#{++_counter}", SessionId = report.SessionId,
        Title = report.Title, Artist = report.Artist, Album = report.Album,
        // Carried over from a track that never made it to the screen, so constant skipping cannot postpone forever.
        WaitingSince = _next?.WaitingSince ?? now,
        OldPicture = report.Album is not null && report.Album == _shown?.Album ? null : _shown?.Artwork?.Hash,
        NotBefore = now,
        // An unchanged, advanced timeline still belongs to the previous track.
        StaleTimeline = previous is not null && previous.PositionAt == report.PositionAt && PositionOf(report, now) > StalePosition
            ? report.PositionAt : null,
    };

    /// <summary>Details may be filled in later, but a detail that differs means another track.</summary>
    private static bool SameTrack(Track track, SessionReport report)
    {
        static bool Fits(string? known, string? reported) => known is null || known == reported;
        static bool FitsOrMissing(string? known, string? reported) => reported is null || Fits(known, reported);
        return track.SessionId == report.SessionId && Fits(track.Title, report.Title) && FitsOrMissing(track.Artist, report.Artist) && FitsOrMissing(track.Album, report.Album);
    }

    private static void Fill(Track track, SessionReport report)
    {
        track.Title ??= report.Title;
        track.Artist ??= report.Artist;
        track.Album ??= report.Album;
    }

    private bool Advance(DateTimeOffset now)
    {
        Deadline = null;
        if (_next is { } next)
        {
            var due = next.NotBefore;
            if (due < _shownAt + MinTrackInterval && _shown is not null) due = _shownAt + MinTrackInterval;
            // The picture of the previous track is often reported once more with the new title: give the real one a moment.
            var mayBeStale = next.Artwork is { } art && art.Hash == _shown?.Artwork?.Hash;
            if ((!next.ArtworkKnown || mayBeStale) && due < next.WaitingSince + ArtworkWait) due = next.WaitingSince + ArtworkWait;
            // No wait is longer than this, so a later time means the clock was set back. The caller's times may be slightly
            // out of order as well; that is not a reason to show a track early.
            if (now < due && due - now <= BlankGrace + ClockSlack)
            {
                Deadline = due;
            }
            else
            {
                Direction = _command is { } c && (now - c.At).Duration() <= CommandWindow ? c.Direction : NavigationDirection.Next;
                (_shown, _next, _shownAt, _seek) = (next, null, now, null);
            }
        }

        var before = Current;
        Current = Compose(now);
        return Current != before;
    }

    private MediaSnapshot? Compose(DateTimeOffset now)
    {
        if (_report is not { } r || _shown is not { } track) return null;
        // While a change is pending, the timeline and the session may already be those of the next track.
        if (_next is not null && Current is not null)
            return _next.SessionId == _shown.SessionId ? Current with { State = r.State, Commands = r.Commands } : Current;

        var (position, duration, at) = (r.Position, r.Duration, r.PositionAt);
        if (track.StaleTimeline == at) (position, duration) = (null, null);
        if (_seek is { } seek)
        {
            if (at > seek.At || (now - seek.At).Duration() > SeekWindow) _seek = null;
            else (position, at) = (seek.Position, seek.At);
        }
        return new(r.SessionId, r.AppName, track.Key, track.Title, track.Artist, track.Album, r.State, r.Commands,
            position, duration, at, PlaybackClock.EffectiveRate(r.PlaybackRate), track.Artwork);
    }

    private static TimeSpan PositionOf(SessionReport r, DateTimeOffset now) =>
        PlaybackClock.Extrapolate(r.Position, r.Duration, r.PositionAt, r.PlaybackRate, r.State, now) ?? TimeSpan.Zero;
}
