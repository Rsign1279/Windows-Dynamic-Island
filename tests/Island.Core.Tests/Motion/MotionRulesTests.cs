using Island.Core.Motion;

namespace Island.Core.Tests.Motion;

public class MotionRulesTests
{
    [Fact]
    public void A_pill_is_perfect_in_every_frame_between_pills()
    {
        var spring = new Spring(15, 0.4); // bouncier than any preset
        var now = TimeSpan.Zero;
        var height = SpringTrack.AtRest(36);
        var radius = SpringTrack.AtRest(MotionRules.RadiusTarget(36, 18));
        double[] heights = [10, 52, 36, 10, 44];
        foreach (var target in heights)
        {
            height = height.Retarget(now, target, spring);
            radius = radius.Retarget(now, MotionRules.RadiusTarget(target, target / 2), spring);
            for (var frame = 0; frame < 12; frame++, now += TimeSpan.FromMilliseconds(8))
            {
                var h = height.At(now).Value;
                Assert.Equal(h / 2, MotionRules.DrawnRadius(300, h, radius.At(now).Value), 9);
            }
        }
    }

    [Fact]
    public void Contracting_a_panel_ends_as_a_perfect_pill()
    {
        var spring = MotionProfile.Default.Contract;
        var height = SpringTrack.AtRest(220).Retarget(TimeSpan.Zero, 36, spring);
        var radius = SpringTrack.AtRest(32).Retarget(TimeSpan.Zero, MotionRules.RadiusTarget(36, 18), spring);
        for (var ms = 0; ms < 900; ms += 4)
        {
            var now = TimeSpan.FromMilliseconds(ms);
            var h = height.At(now).Value;
            var r = MotionRules.DrawnRadius(300, h, radius.At(now).Value);
            // Never squarer than the panel was, and a pill as soon as it is low enough.
            Assert.True(h <= 64 ? r == h / 2 : r >= 32);
        }
    }

    [Fact]
    public void Drawn_radius_is_never_negative_or_too_large()
    {
        Assert.Equal(0, MotionRules.DrawnRadius(0, 0, 10));
        Assert.Equal(0, MotionRules.DrawnRadius(100, 40, -5));
        Assert.Equal(5, MotionRules.DrawnRadius(10, 40, 32));
        Assert.Equal(32, MotionRules.DrawnRadius(400, 220, 32));
        Assert.Equal(32, MotionRules.RadiusTarget(220, 32));
    }

    [Theory]
    [InlineData(new[] { 0.0, 0, 0 }, -1, 0)]      // first content
    [InlineData(new[] { 1.0, 0, 0 }, 0, 1)]       // at rest: a free layer
    [InlineData(new[] { 0.7, 0.2, 0 }, 1, 1)]     // quick skip: replace what has barely appeared
    [InlineData(new[] { 0.5, 0.6, 0 }, 1, 2)]     // both visible: third layer
    [InlineData(new[] { 0.5, 0.05, 0.6 }, 2, 1)]  // all in use: the faintest
    public void Newest_content_gets_the_least_disturbing_layer(double[] opacities, int current, int expected) =>
        Assert.Equal(expected, MotionRules.PickLayer(opacities, current));

    [Fact]
    public void Quick_skips_never_cut_a_clearly_visible_layer()
    {
        var profile = MotionProfile.Default;
        foreach (var gap in new[] { 8, 16, 33, 50, 80, 120, 200 })
        {
            var layers = new[] { SpringTrack.AtRest(1), SpringTrack.AtRest(0), SpringTrack.AtRest(0) };
            var current = 0;
            for (var i = 1; i <= 100; i++)
            {
                var now = TimeSpan.FromMilliseconds(i * gap);
                var next = MotionRules.PickLayer([.. layers.Select(l => l.At(now).Value)], current);
                if (next == current) continue;
                Assert.InRange(layers[next].At(now).Value, -0.01, MotionRules.BarelyVisible);
                layers[current] = layers[current].Retarget(now, 0, profile.FadeOut);
                layers[next] = SpringTrack.AtRest(0).Retarget(now, 1, profile.FadeIn);
                current = next;
            }
        }
    }

    [Fact]
    public void Frame_report_counts_refreshes_without_a_callback()
    {
        var report = FrameReport.From([8.3, 8.4, 8.3, 25.0, 8.3, double.NaN], 1000 / 120.0);
        Assert.Equal(5, report.Count);
        Assert.Equal(2, report.MissedVsyncs);
        Assert.Equal(25, report.MaxMs);
        Assert.Equal(25, report.P95Ms);
        Assert.Equal(2, FrameReport.From([16.7, 16.7, 50.1], 0).MissedVsyncs);
        Assert.Equal(0, FrameReport.From([], 0).Count);
        Assert.Equal(0, FrameReport.From([0, 0], double.NaN).MissedVsyncs);
    }
}
