using Island.Core.Motion;

namespace Island.Core.Tests.Motion;

public class SpringTests
{
    public static TheoryData<double> Ratios => new(0.05, 0.3, 0.76, 0.99, 0.9999, 0.99995, 1, 1.00005, 1.0002, 1.5, 4, 10);

    private static readonly TimeSpan Period = TimeSpan.FromSeconds(0.42);

    [Theory, MemberData(nameof(Ratios))]
    public void Closed_form_matches_numerical_integration(double ratio)
    {
        var spring = Spring.FromPeriod(ratio, Period);
        double x = 220, v = -900, k = spring.AngularFrequency * spring.AngularFrequency, c = 2 * spring.Decay;
        const double h = 1e-4;
        for (var i = 1; i <= 8000; i++)
        {
            // Fourth-order Runge-Kutta on x'' = -kx - cx'
            double a1 = -k * x - c * v;
            double v2 = v + h / 2 * a1, a2 = -k * (x + h / 2 * v) - c * v2;
            double v3 = v + h / 2 * a2, a3 = -k * (x + h / 2 * v2) - c * v3;
            double v4 = v + h * a3, a4 = -k * (x + h * v3) - c * v4;
            x += h / 6 * (v + 2 * v2 + 2 * v3 + v4);
            v += h / 6 * (a1 + 2 * a2 + 2 * a3 + a4);
            if (i % 500 != 0) continue;
            var (ex, ev) = spring.Evaluate(220, -900, i * h);
            // The critical band treats ratios within 1e-4 of 1 as exactly 1.
            Assert.Equal(x, ex, 0.02);
            Assert.Equal(v, ev, 0.5);
        }
    }

    [Theory, MemberData(nameof(Ratios))]
    public void Starts_at_the_given_state_and_ends_at_the_target(double ratio)
    {
        var spring = Spring.FromPeriod(ratio, Period);
        var (x, v) = spring.Evaluate(-150, 3000, 0);
        Assert.Equal(-150, x, 9);
        Assert.Equal(3000, v, 6);
        foreach (var t in new[] { 1e4, double.MaxValue, double.PositiveInfinity })
        {
            (x, v) = spring.Evaluate(-150, 3000, t);
            Assert.Equal(0, x, 9);
            Assert.Equal(0, v, 9);
        }
    }

    [Theory, MemberData(nameof(Ratios))]
    public void Stays_within_tolerance_after_settling(double ratio)
    {
        var spring = Spring.FromPeriod(ratio, Period);
        foreach (var (d, v) in new[] { (220.0, 0.0), (-220, 5000), (0, 4000), (30, -30 * spring.AngularFrequency), (0.05, 200) })
        {
            var settle = spring.SettleSeconds(d, v, 0.1);
            Assert.InRange(settle, 0, 60);
            for (var i = 0; i < 400; i++)
                Assert.InRange(Math.Abs(spring.Evaluate(d, v, settle + i * 0.005).Displacement), 0, 0.1 + 1e-6);
        }
        Assert.Equal(0, spring.SettleSeconds(0, 0, 0.1));
        Assert.Equal(0, spring.SettleSeconds(0.05, 0, 0.1));
    }

    [Theory, MemberData(nameof(Ratios))]
    public void Range_matches_a_fine_scan(double ratio)
    {
        var spring = Spring.FromPeriod(ratio, Period);
        foreach (var (d, v) in new[] { (100.0, 0.0), (-100, 0), (100, 6000), (100, -6000), (-100, 6000), (0, 500), (0, -500), (0, 0) })
        {
            double min = 0, max = 0;
            for (var t = 0.0; t < 6; t += 0.0005)
            {
                var x = spring.Evaluate(d, v, t).Displacement;
                (min, max) = (Math.Min(min, x), Math.Max(max, x));
            }
            var range = spring.Range(d, v);
            Assert.Equal(min, range.Min, 0.02);
            Assert.Equal(max, range.Max, 0.02);
        }
    }

    [Fact]
    public void Overshoot_formula_matches_the_motion()
    {
        var spring = Spring.FromPeriod(0.7, Period);
        Assert.Equal(-100 * spring.Overshoot, spring.Range(100, 0).Min, 6);
        Assert.Equal(0, Spring.FromPeriod(1, Period).Overshoot);
        Assert.Equal(0, Spring.FromPeriod(2, Period).Overshoot);
    }

    [Theory, MemberData(nameof(Ratios))]
    public void A_kick_bulges_by_the_requested_distance(double ratio)
    {
        var spring = Spring.FromPeriod(ratio, Period);
        Assert.Equal(7, spring.Range(0, spring.KickFor(7)).Max, 6);
    }

    [Fact]
    public void Physical_and_period_parameters_describe_the_same_spring()
    {
        // m = 2, zeta = 0.75, period = 0.5 s  =>  k = m w^2, c = 2 zeta m w
        const double m = 2, zeta = 0.75, w = Math.Tau / 0.5;
        var physical = Spring.FromPhysical(m, m * w * w, 2 * zeta * m * w);
        var period = Spring.FromPeriod(zeta, TimeSpan.FromSeconds(0.5));
        Assert.Equal(period.AngularFrequency, physical.AngularFrequency, 9);
        Assert.Equal(period.DampingRatio, physical.DampingRatio, 9);
        Assert.Equal(0.5, physical.Period.TotalSeconds, 6);

        // One period without damping returns to the start; with damping the turning points are period / (2 sqrt(1 - zeta^2)) apart.
        var first = Math.PI / period.Split;
        Assert.Equal(0.25 / Math.Sqrt(1 - zeta * zeta), first, 9);
        Assert.Equal(0, period.Evaluate(100, 0, first).Velocity, 6);
    }

    [Fact]
    public void Nonsense_parameters_still_give_a_usable_spring()
    {
        double[] bad = [double.NaN, 0, -1, double.PositiveInfinity, double.NegativeInfinity, double.Epsilon, double.MaxValue];
        foreach (var w in bad)
        foreach (var z in bad)
        {
            var spring = new Spring(w, z);
            Assert.InRange(spring.AngularFrequency, 0.1, 1000);
            Assert.InRange(spring.DampingRatio, 0.05, 10);
            Assert.True(double.IsFinite(spring.Evaluate(100, 100, 0.1).Displacement));
        }
        Assert.Equal(0, default(Spring).Evaluate(100, 0, 60).Displacement, 6);
        Assert.True(double.IsFinite(Spring.FromPeriod(0.8, TimeSpan.Zero).AngularFrequency));
        Assert.True(double.IsFinite(Spring.FromPhysical(0, 0, 0).AngularFrequency));
        Assert.Equal(100, new Spring(15, 0.8).Evaluate(100, 0, double.NaN).Displacement, 9);
        Assert.Equal(100, new Spring(15, 0.8).Evaluate(100, 0, -5).Displacement, 9);
    }
}
