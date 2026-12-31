namespace Island.Core.Media;

public enum PlaybackState { None, Playing, Paused, Stopped, Changing }

[Flags]
public enum MediaCommands { None = 0, Play = 1, Pause = 2, Next = 4, Previous = 8, Seek = 16, Volume = 32 }

public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>Colors taken from artwork, already adjusted to be legible on black.</summary>
public sealed record Palette(Rgb Primary, Rgb Secondary, Rgb Glow, bool IsFallback)
{
    public static readonly Palette Neutral = new(new(235, 235, 240), new(150, 150, 158), new(40, 40, 44), true);
}

/// <param name="Bytes">Encoded image.</param>
/// <param name="Hash">Content hash; cache key for decoded images and palettes.</param>
public sealed record Artwork(byte[] Bytes, string Hash, Palette Palette);

/// <summary>One immutable view of the active session. Null means the app did not provide it.</summary>
/// <param name="TrackKey">Changes exactly when the track changes. Late artwork carries its key so it can be discarded.</param>
/// <param name="PositionAt">When <paramref name="Position"/> was measured; the UI extrapolates while playing.</param>
public sealed record MediaSnapshot(
    string SessionId,
    string AppName,
    string TrackKey,
    string? Title,
    string? Artist,
    string? Album,
    PlaybackState State,
    MediaCommands Commands,
    TimeSpan? Position,
    TimeSpan? Duration,
    DateTimeOffset PositionAt,
    double PlaybackRate,
    Artwork? Artwork);

public sealed record MediaSessionInfo(string Id, string AppName, bool IsSystemCurrent);

/// <summary>Which way the last track change went. Next unless the user just asked for the previous track.</summary>
public enum NavigationDirection { Next, Previous }

public interface IMediaService
{
    MediaSnapshot? Current { get; }
    NavigationDirection Direction => NavigationDirection.Next;
    IReadOnlyList<MediaSessionInfo> Sessions { get; }
    /// <summary>Null follows the session Windows considers current.</summary>
    string? PinnedSessionId { get; set; }
    event Action? Changed;
    Task<bool> PlayPauseAsync();
    Task<bool> NextAsync();
    Task<bool> PreviousAsync();
    Task<bool> SeekAsync(TimeSpan position);
    /// <summary>Volume of the playing app's audio session, 0 to 1, or null when it cannot be matched to one.</summary>
    double? GetVolume();
    bool SetVolume(double volume);
}

public enum SpectrumSource
{
    /// <summary>No audio data; the UI shows a plain playback indicator.</summary>
    Decorative,
    /// <summary>Whole-system mix.</summary>
    SystemLoopback,
    /// <summary>Only the playing app's process tree.</summary>
    ProcessLoopback,
}

public interface ISpectrumService
{
    SpectrumSource Source { get; }
    int BandCount { get; }
    /// <summary>Reference-counted by the UI: capture runs only while a visualizer is on screen.</summary>
    void Start();
    void Stop();
    /// <summary>Copies smoothed band levels, 0 to 1. Returns false when there is no real audio data.</summary>
    bool TryRead(Span<float> bands);
}
