namespace Island.Core.Media;

/// <summary>Turns the occasional positions apps report into a continuous one, and rejects impossible timelines.</summary>
public static class PlaybackClock
{
    private static readonly TimeSpan LongestTrack = TimeSpan.FromDays(2);
    private static readonly TimeSpan OldestReport = TimeSpan.FromDays(1);

    /// <summary>Position at <paramref name="now"/>, or null when the app gives no usable timeline.</summary>
    public static TimeSpan? PositionAt(MediaSnapshot media, DateTimeOffset now) =>
        Extrapolate(media.Position, media.Duration, media.PositionAt, media.PlaybackRate, media.State, now);

    public static TimeSpan? Extrapolate(
        TimeSpan? position, TimeSpan? duration, DateTimeOffset reportedAt, double rate, PlaybackState state, DateTimeOffset now)
    {
        if (position is not { } start) return null;
        var elapsed = now - reportedAt;
        // A clock that was changed, or an app that never fills in the report time, must not move the position.
        if (state == PlaybackState.Playing && elapsed > TimeSpan.Zero && elapsed < OldestReport) start += elapsed * EffectiveRate(rate);
        if (start < TimeSpan.Zero) return TimeSpan.Zero;
        return duration is { } end && start > end ? end : start;
    }

    /// <summary>Completed share of the track, 0 to 1, or null without a position and a duration.</summary>
    public static double? Progress(MediaSnapshot media, DateTimeOffset now) =>
        media.Duration is { } d && d > TimeSpan.Zero && PositionAt(media, now) is { } p ? Math.Clamp(p / d, 0, 1) : null;

    /// <summary>Several players report 0, or nothing, while playing at normal speed.</summary>
    public static double EffectiveRate(double rate) => double.IsFinite(rate) && rate is > 0 and <= 16 ? rate : 1;

    /// <summary>
    /// Validates what an app reported. Live streams and players without a timeline come out as (null, null).
    /// </summary>
    public static (TimeSpan? Position, TimeSpan? Duration) Normalize(TimeSpan start, TimeSpan end, TimeSpan position)
    {
        if (end <= start || end - start > LongestTrack) return (null, null);
        var duration = end - start;
        // Clamped, because players may report a position a little past either end.
        var relative = position - start;
        return (relative < TimeSpan.Zero ? TimeSpan.Zero : relative > duration ? duration : relative, duration);
    }

    public static string Format(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
}
