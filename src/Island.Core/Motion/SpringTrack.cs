namespace Island.Core.Motion;

public readonly record struct MotionSample(double Value, double Velocity);

/// <summary>
/// One animated number. Retargeting starts a new spring from the exact value and velocity of the old one,
/// so an interruption never shows as a jump or a stall. Immutable; time is passed in.
/// </summary>
public readonly record struct SpringTrack
{
    public double StartValue { get; private init; }
    public double StartVelocity { get; private init; }
    public double Target { get; private init; }
    public TimeSpan StartedAt { get; private init; }
    public Spring Spring { get; private init; }

    public static SpringTrack AtRest(double value) => new() { StartValue = Finite(value, 0), Target = Finite(value, 0) };

    public MotionSample At(TimeSpan now)
    {
        var (displacement, velocity) = Spring.Evaluate(StartValue - Target, StartVelocity, (now - StartedAt).TotalSeconds);
        return new(Target + displacement, velocity);
    }

    /// <param name="delay">Holds the current value this long before moving.</param>
    public SpringTrack Retarget(TimeSpan now, double target, Spring spring, TimeSpan delay = default)
    {
        var s = At(now);
        return new()
        {
            StartValue = s.Value,
            StartVelocity = s.Velocity,
            Target = Finite(target, Target),
            StartedAt = now + (delay > TimeSpan.Zero ? delay : TimeSpan.Zero),
            Spring = spring,
        };
    }

    /// <summary>Adds velocity without changing the target.</summary>
    public SpringTrack Kick(TimeSpan now, double velocity, Spring spring)
    {
        var next = Retarget(now, Target, spring);
        return next with { StartVelocity = next.StartVelocity + Finite(velocity, 0) };
    }

    /// <summary>
    /// Re-expresses the running motion in new units (value·gain + shift). Used when layout moves an element
    /// underneath its animation, so that what is on screen does not change.
    /// </summary>
    public SpringTrack Rebase(TimeSpan now, double gain, double shift)
    {
        var s = At(now);
        gain = Finite(gain, 1);
        shift = Finite(shift, 0);
        return this with
        {
            StartValue = s.Value * gain + shift,
            StartVelocity = s.Velocity * gain,
            Target = Target * gain + shift,
            StartedAt = now,
        };
    }

    /// <summary>Time from <paramref name="now"/> until the value stays within <paramref name="tolerance"/> of the target.</summary>
    public TimeSpan TimeToSettle(TimeSpan now, double tolerance)
    {
        var end = StartedAt + TimeSpan.FromSeconds(Spring.SettleSeconds(StartValue - Target, StartVelocity, tolerance));
        return end > now ? end - now : TimeSpan.Zero;
    }

    /// <summary>Lowest and highest value from <paramref name="now"/> on, overshoot included.</summary>
    public (double Min, double Max) RangeFrom(TimeSpan now)
    {
        var s = At(now);
        var (min, max) = Spring.Range(s.Value - Target, s.Velocity);
        return (Target + min, Target + max);
    }

    private static double Finite(double value, double fallback) => double.IsFinite(value) ? value : fallback;
}
