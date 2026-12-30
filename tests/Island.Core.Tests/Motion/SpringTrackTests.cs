using Island.Core.Motion;

namespace Island.Core.Tests.Motion;

public class SpringTrackTests
{
    private static readonly Spring Expand = MotionProfile.Default.Expand, Contract = MotionProfile.Default.Contract;
    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void Interruption_keeps_value_and_velocity()
    {
        var track = SpringTrack.AtRest(180).Retarget(Ms(0), 400, Expand);
        var before = track.At(Ms(90));
        Assert.True(before.Velocity > 500);
        var after = track.Retarget(Ms(90), 120, Contract).At(Ms(90));
        Assert.Equal(before.Value, after.Value, 9);
        Assert.Equal(before.Velocity, after.Velocity, 9);
        // It keeps moving the old way first, as a physical object would.
        Assert.True(track.Retarget(Ms(90), 120, Contract).At(Ms(95)).Value > before.Value);
    }

    [Fact]
    public void Random_interruptions_never_jump_and_still_arrive()
    {
        var random = new Random(7);
        var track = SpringTrack.AtRest(120);
        var now = TimeSpan.Zero;
        for (var i = 0; i < 2000; i++)
        {
            var spring = new Spring(5 + random.NextDouble() * 40, 0.4 + random.NextDouble());
            var next = track.Retarget(now, random.Next(10, 500), spring);
            var (a, b) = (track.At(now), next.At(now));
            Assert.Equal(a.Value, b.Value, 6);
            Assert.Equal(a.Velocity, b.Velocity, 6);
            Assert.InRange(b.Value, -2000, 3000);
            track = next;
            now += Ms(random.NextDouble() * 120);
        }
        Assert.Equal(track.Target, track.At(now + track.TimeToSettle(now, 0.1)).Value, 0.1);
    }

    [Fact]
    public void Retargeting_to_the_same_target_does_not_change_the_motion()
    {
        var track = SpringTrack.AtRest(0).Retarget(Ms(0), 100, Expand);
        var again = track;
        for (var t = 10; t < 400; t += 10) again = again.Retarget(Ms(t), 100, Expand);
        for (var t = 400; t < 800; t += 50) Assert.Equal(track.At(Ms(t)).Value, again.At(Ms(t)).Value, 6);
    }

    [Fact]
    public void Delay_holds_the_value_and_counts_towards_settling()
    {
        var track = SpringTrack.AtRest(8).Retarget(Ms(100), 0, Expand, Ms(60));
        Assert.Equal(8, track.At(Ms(100)).Value);
        Assert.Equal(8, track.At(Ms(160)).Value);
        Assert.True(track.At(Ms(200)).Value < 8);
        var undelayed = SpringTrack.AtRest(8).Retarget(Ms(100), 0, Expand);
        Assert.Equal(undelayed.TimeToSettle(Ms(100), 0.1) + Ms(60), track.TimeToSettle(Ms(100), 0.1));
        Assert.Equal(undelayed, SpringTrack.AtRest(8).Retarget(Ms(100), 0, Expand, Ms(-50)));
    }

    [Fact]
    public void Rebase_converts_the_running_motion_to_new_units()
    {
        var track = SpringTrack.AtRest(0).Retarget(Ms(0), 100, Expand);
        var rebased = track.Rebase(Ms(80), 0.5, 20);
        for (var t = 80; t < 600; t += 20)
        {
            Assert.Equal(track.At(Ms(t)).Value * 0.5 + 20, rebased.At(Ms(t)).Value, 6);
            Assert.Equal(track.At(Ms(t)).Velocity * 0.5, rebased.At(Ms(t)).Velocity, 6);
        }
    }

    [Fact]
    public void A_kick_returns_to_the_same_target()
    {
        var track = SpringTrack.AtRest(8).Kick(Ms(0), Expand.KickFor(7), Expand);
        Assert.Equal(15, track.RangeFrom(Ms(0)).Max, 6);
        Assert.Equal(8, track.At(Ms(3000)).Value, 6);
    }

    [Fact]
    public void Range_covers_overshoot_but_not_the_past()
    {
        var track = SpringTrack.AtRest(180).Retarget(Ms(0), 400, Expand);
        var (min, max) = track.RangeFrom(Ms(0));
        Assert.Equal(180, min, 6);
        Assert.Equal(400 + 220 * Expand.Overshoot, max, 6);
        Assert.True(track.RangeFrom(Ms(100)).Min > 180);
        Assert.Equal(400, track.RangeFrom(Ms(5000)).Max, 6);
    }

    [Fact]
    public void Bad_numbers_and_clocks_are_harmless()
    {
        var track = SpringTrack.AtRest(double.NaN).Retarget(Ms(0), 100, Expand);
        Assert.Equal(100, track.Retarget(Ms(50), double.NaN, Expand).Target);
        Assert.Equal(100, track.Retarget(Ms(50), double.PositiveInfinity, Expand).Target);
        Assert.True(double.IsFinite(track.Kick(Ms(50), double.NaN, Expand).At(Ms(60)).Value));
        Assert.True(double.IsFinite(track.Rebase(Ms(50), double.PositiveInfinity, double.NaN).At(Ms(60)).Value)); // zero-sized element
        Assert.Equal(0, track.At(Ms(-1000)).Value);
        Assert.Equal(100, track.At(TimeSpan.MaxValue).Value, 9);
        Assert.Equal(TimeSpan.Zero, track.TimeToSettle(TimeSpan.MaxValue, 0.1));
        Assert.Equal(TimeSpan.Zero, default(SpringTrack).TimeToSettle(Ms(0), 0.1));
    }
}
