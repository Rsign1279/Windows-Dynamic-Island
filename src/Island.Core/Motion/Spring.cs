namespace Island.Core.Motion;

/// <summary>
/// A damped harmonic oscillator, solved in closed form: position and velocity follow directly from elapsed
/// time, so the result does not depend on frame rate. Displacements are relative to the target.
/// </summary>
public readonly record struct Spring
{
    private const double CriticalBand = 1e-4;
    private readonly double _omega, _zeta;

    /// <param name="angularFrequency">Undamped angular frequency in rad/s; larger is faster.</param>
    /// <param name="dampingRatio">Below 1 overshoots, 1 is critical, above 1 creeps in.</param>
    public Spring(double angularFrequency, double dampingRatio)
    {
        _omega = double.IsFinite(angularFrequency) && angularFrequency > 0 ? Math.Clamp(angularFrequency, 0.1, 1000) : 0;
        _zeta = double.IsFinite(dampingRatio) && dampingRatio > 0 ? Math.Clamp(dampingRatio, 0.05, 10) : 0;
    }

    // Zero means "not given", which also makes default(Spring) usable.
    public double AngularFrequency => _omega > 0 ? _omega : 20;
    public double DampingRatio => _zeta > 0 ? _zeta : 1;

    /// <summary>Duration of one oscillation without damping: 2π divided by the angular frequency.</summary>
    public TimeSpan Period => TimeSpan.FromSeconds(Math.Tau / AngularFrequency);

    public static Spring FromPeriod(double dampingRatio, TimeSpan period) => new(Math.Tau / period.TotalSeconds, dampingRatio);

    public static Spring FromPhysical(double mass, double stiffness, double damping) =>
        new(Math.Sqrt(stiffness / mass), damping / (2 * Math.Sqrt(stiffness * mass)));

    /// <summary>How far past the target the spring travels when released at rest, as a fraction of the distance.</summary>
    public double Overshoot => IsUnderdamped ? Math.Exp(-Math.PI * DampingRatio / Math.Sqrt(1 - DampingRatio * DampingRatio)) : 0;

    /// <summary>ζω, the rate at which the envelope decays.</summary>
    public double Decay => DampingRatio * AngularFrequency;

    /// <summary>ω·√|1−ζ²|: the damped frequency when underdamped, the spread of the two decay rates when overdamped.</summary>
    public double Split => IsCritical ? 0 : AngularFrequency * Math.Sqrt(Math.Abs(1 - DampingRatio * DampingRatio));

    public bool IsCritical => Math.Abs(DampingRatio - 1) < CriticalBand;
    public bool IsUnderdamped => !IsCritical && DampingRatio < 1;

    public (double Displacement, double Velocity) Evaluate(double displacement, double velocity, double seconds)
    {
        var t = seconds > 0 ? Math.Min(seconds, 1e6) : 0;
        double a = Decay, w = Split, b = velocity + a * displacement;
        if (IsUnderdamped)
        {
            var (sin, cos) = Math.SinCos(w * t);
            var e = Math.Exp(-a * t);
            var x = e * (displacement * cos + b / w * sin);
            return (x, e * (b * cos - w * displacement * sin) - a * x);
        }
        if (IsCritical)
        {
            var e = Math.Exp(-a * t);
            var x = e * (displacement + b * t);
            return (x, e * b - a * x);
        }
        double slow = (displacement + b / w) / 2 * Math.Exp((w - a) * t), fast = (displacement - b / w) / 2 * Math.Exp(-(w + a) * t);
        return (slow + fast, (w - a) * slow - (w + a) * fast);
    }

    /// <summary>Seconds after which the displacement stays within <paramref name="tolerance"/>.</summary>
    public double SettleSeconds(double displacement, double velocity, double tolerance)
    {
        tolerance = Math.Max(tolerance, 1e-9);
        double a = Decay, w = Split, d = Math.Abs(displacement), b = velocity + a * displacement;
        if (IsUnderdamped)
        {
            var amplitude = Math.Sqrt(d * d + b / w * (b / w));
            return amplitude <= tolerance ? 0 : Math.Log(amplitude / tolerance) / a;
        }

        // The bound falls monotonically after its peak, which only the critical case can have at t > 0.
        b = Math.Abs(b);
        double low = 0;
        Func<double, double> bound;
        if (IsCritical)
        {
            bound = t => (d + b * t) * Math.Exp(-a * t);
            if (b > a * d) low = 1 / a - d / b;
        }
        else
        {
            double slow = Math.Abs(displacement + (velocity + a * displacement) / w) / 2, fast = Math.Abs(displacement - (velocity + a * displacement) / w) / 2;
            bound = t => slow * Math.Exp((w - a) * t) + fast * Math.Exp(-(w + a) * t);
        }
        if (bound(low) <= tolerance) return 0;
        var high = low + 1 / a;
        while (bound(high) > tolerance && high < 1e6) high = low + (high - low) * 2;
        for (var i = 0; i < 40; i++)
        {
            var mid = (low + high) / 2;
            if (bound(mid) > tolerance) low = mid; else high = mid;
        }
        return high;
    }

    /// <summary>Lowest and highest displacement reached from now on, including the start and the target.</summary>
    public (double Min, double Max) Range(double displacement, double velocity)
    {
        double min = Math.Min(displacement, 0), max = Math.Max(displacement, 0);
        double a = Decay, w = Split, b = velocity + a * displacement;
        double turn;
        if (IsUnderdamped)
        {
            // Each later turning point is on the other side and smaller, so two are enough.
            turn = Math.Atan2(velocity * w, w * w * displacement + a * b) / w;
            if (turn < 0) turn += Math.PI / w;
            Include(Evaluate(displacement, velocity, turn + Math.PI / w).Displacement);
        }
        else if (IsCritical) turn = velocity / (a * b);
        else turn = Math.Log((a + w) * (displacement - b / w) / ((w - a) * (displacement + b / w))) / (2 * w);
        if (double.IsFinite(turn) && turn > 0) Include(Evaluate(displacement, velocity, turn).Displacement);
        return (min, max);

        void Include(double x)
        {
            min = Math.Min(min, x);
            max = Math.Max(max, x);
        }
    }

    /// <summary>Velocity that makes a spring at rest bulge by <paramref name="distance"/> before returning.</summary>
    public double KickFor(double distance)
    {
        var (_, peak) = Range(0, 1);
        return peak > 0 ? distance / peak : 0;
    }
}
