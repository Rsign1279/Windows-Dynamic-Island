using Island.Core.Motion;
using Island.Core.Settings;

namespace Island.Core.Tests.Motion;

public class MotionProfileTests
{
    [Fact]
    public void Expand_overshoots_lightly_and_contract_practically_not()
    {
        Assert.InRange(MotionProfile.Default.Expand.Overshoot, 0.015, 0.04);
        Assert.InRange(MotionProfile.Default.Contract.Overshoot, 0, 0.001);
        Assert.InRange(MotionProfile.Default.Artwork.Overshoot, 0.03, 0.07);
    }

    [Theory, InlineData(0), InlineData(0.5), InlineData(1)]
    public void Morphs_feel_immediate_and_finish_soon(double intensity)
    {
        var profile = MotionProfile.From(new IslandSettings { AnimationIntensity = intensity }, false);
        foreach (var spring in new[] { profile.Expand, profile.Contract })
        {
            Assert.InRange(Math.Abs(spring.Evaluate(220, 0, 0.2).Displacement), 0, 220 * 0.25);
            Assert.InRange(spring.SettleSeconds(220, 0, 0.1), 0.2, 0.9);
        }
        Assert.InRange(profile.FadeOut.SettleSeconds(1, 0, 0.004), 0.05, 0.25);
    }

    [Fact]
    public void Intensity_scales_overshoot_and_not_speed()
    {
        double last = -1;
        foreach (var intensity in new[] { 0, 0.25, 0.5, 0.75, 1 })
        {
            var profile = new MotionProfile { Intensity = intensity };
            Assert.True(profile.Expand.Overshoot > last || intensity == 0);
            Assert.Equal(MotionProfile.Default.Expand.AngularFrequency, profile.Expand.AngularFrequency, 9);
            last = profile.Expand.Overshoot;
        }
        Assert.Equal(0, new MotionProfile { Intensity = 0 }.Expand.Overshoot);
        Assert.Equal(0, MotionProfile.Default.FadeIn.Overshoot);
        Assert.Equal(0, MotionProfile.Default.FadeOut.Overshoot);
    }

    [Fact]
    public void Settings_are_sanitized_and_either_switch_reduces_motion()
    {
        Assert.Equal(1, MotionProfile.From(new IslandSettings { AnimationIntensity = double.NaN }, false).Intensity);
        Assert.Equal(1, MotionProfile.From(new IslandSettings { AnimationIntensity = 9 }, false).Intensity);
        Assert.Equal(0, MotionProfile.From(new IslandSettings { AnimationIntensity = -9 }, false).Intensity);
        Assert.False(MotionProfile.From(new IslandSettings(), false).ReducedMotion);
        Assert.True(MotionProfile.From(new IslandSettings(), true).ReducedMotion);
        Assert.True(MotionProfile.From(new IslandSettings { ReducedMotion = true }, false).ReducedMotion);
    }
}
