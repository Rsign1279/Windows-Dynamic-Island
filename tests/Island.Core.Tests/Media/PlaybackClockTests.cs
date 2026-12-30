using Island.Core.Media;

namespace Island.Core.Tests.Media;

public class PlaybackClockTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    private static double? At(double after, double rate = 1, PlaybackState state = PlaybackState.Playing, double? duration = 100, DateTimeOffset? reported = null) =>
        PlaybackClock.Extrapolate(S(10), duration is { } d ? S(d) : null, reported ?? T0, rate, state, T0 + S(after))?.TotalSeconds;

    [Fact]
    public void Runs_only_while_playing()
    {
        Assert.Equal(15, At(5));
        Assert.Equal(20, At(5, rate: 2));
        Assert.Equal(10, At(5, state: PlaybackState.Paused));
        Assert.Equal(100, At(500));
        Assert.Equal(510, At(500, duration: null));
    }

    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)] [InlineData(1000)]
    public void Bogus_rate_counts_as_normal_speed(double rate) => Assert.Equal(15, At(5, rate));

    [Fact]
    public void Bogus_report_time_does_not_move_the_position()
    {
        Assert.Equal(10, At(0, reported: new(1601, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.Equal(10, At(0, reported: DateTimeOffset.MinValue));
        Assert.Equal(10, At(0, reported: T0 + TimeSpan.FromHours(3)));
    }

    [Fact]
    public void Timeline_is_validated()
    {
        Assert.Equal((null, null), PlaybackClock.Normalize(S(0), S(0), S(12)));
        Assert.Equal((null, null), PlaybackClock.Normalize(S(10), S(5), S(7)));
        Assert.Equal((null, null), PlaybackClock.Normalize(S(0), TimeSpan.MaxValue, S(7)));
        Assert.Equal((S(5), S(50)), PlaybackClock.Normalize(S(100), S(150), S(105)));
        Assert.Equal((S(0), S(50)), PlaybackClock.Normalize(S(0), S(50), S(-3)));
        Assert.Equal((S(50), S(50)), PlaybackClock.Normalize(S(0), S(50), S(300)));
    }

    [Fact]
    public void Formats_times()
    {
        Assert.Equal("0:07", PlaybackClock.Format(S(7.9)));
        Assert.Equal("3:05", PlaybackClock.Format(S(185)));
        Assert.Equal("26:01:09", PlaybackClock.Format(S(26 * 3600 + 69)));
    }
}
