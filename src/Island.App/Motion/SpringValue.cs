using Island.Core.Motion;
using Microsoft.UI.Composition;

namespace Island.App.Motion;

/// <summary>
/// One spring-driven scalar in a property set. A linear clock runs on the compositor and an expression turns it into the
/// spring curve; <see cref="Track"/> is the same curve for the UI thread. Once settled the clock stops and nothing is redrawn.
/// </summary>
internal sealed class SpringValue
{
    private readonly CompositionPropertySet _set;
    private readonly string _name, _time;
    private readonly double _tolerance;
    private bool _animated;

    public SpringValue(CompositionPropertySet set, string name, double initial, double tolerance)
    {
        (_set, _name, _time, _tolerance) = (set, name, name + "Time", tolerance);
        Track = SpringTrack.AtRest(initial);
        set.InsertScalar(_name, (float)initial);
        set.InsertScalar(_time, 0);
    }

    public SpringTrack Track { get; private set; }
    public double Now => Track.At(MotionDefaults.Now).Value;
    public TimeSpan TimeToSettle => Track.TimeToSettle(MotionDefaults.Now, _tolerance);

    public void Animate(double target, Spring spring, TimeSpan delay = default)
    {
        // Restarting a motion that already goes there would only cost it a frame.
        if (target == Track.Target && delay <= TimeSpan.Zero && (spring == Track.Spring || TimeToSettle == TimeSpan.Zero)) return;
        Track = Track.Retarget(MotionDefaults.Now, target, spring, delay);
        Start(1, 0, delay);
    }

    public void Kick(double velocity, Spring spring)
    {
        Track = Track.Kick(MotionDefaults.Now, velocity, spring);
        Start(1, 0, default);
    }

    /// <summary>Changes what the current value means (value·gain + shift), then springs back to the present target.</summary>
    public void Rebase(double gain, double shift, Spring spring)
    {
        var now = MotionDefaults.Now;
        Track = Track.Rebase(now, gain, shift).Retarget(now, Track.Target, spring);
        Start(gain, shift, default);
    }

    /// <summary>Applies a value at once, ending any motion.</summary>
    public void Set(double value)
    {
        Stop();
        Track = SpringTrack.AtRest(value);
        _set.InsertScalar(_name, (float)Track.Target);
    }

    public void Finish() => Set(Track.Target);

    public void Stop()
    {
        if (!_animated) return;
        _set.StopAnimation(_name);
        _set.StopAnimation(_time);
        _animated = false;
    }

    private void Start(double gain, double shift, TimeSpan delay)
    {
        var compositor = _set.Compositor;
        // At least a frame, because the compositor may still be a frame behind a track that has just settled.
        var end = Math.Max(Track.Spring.SettleSeconds(Track.StartValue - Track.Target, Track.StartVelocity, _tolerance), 0.02);

        var value = compositor.CreateExpressionAnimation(SpringExpression.Build(Track.Spring, "s." + _time));
        value.SetReferenceParameter("s", _set);
        foreach (var (name, number) in SpringExpression.Parameters(Track, end, gain, shift)) value.SetScalarParameter(name, number);

        // The delay is part of the clock, so the value holds still at time 0 until it is over.
        var clock = compositor.CreateScalarKeyFrameAnimation();
        var linear = compositor.CreateLinearEasingFunction();
        var total = Math.Max(delay.TotalSeconds, 0) + end;
        clock.Duration = TimeSpan.FromSeconds(total);
        clock.InsertKeyFrame(0, 0, linear);
        if (delay > TimeSpan.Zero) clock.InsertKeyFrame((float)(delay.TotalSeconds / total), 0, linear);
        clock.InsertKeyFrame(1, (float)end, linear);

        _set.StartAnimation(_time, clock);
        _set.StartAnimation(_name, value);
        _animated = true;
    }
}
