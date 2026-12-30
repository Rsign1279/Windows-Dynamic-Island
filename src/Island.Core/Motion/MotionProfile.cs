using Island.Core.Settings;

namespace Island.Core.Motion;

public enum SlideDirection { None, Next, Previous }

/// <summary>
/// The springs the app uses, derived from the user's settings. Intensity scales overshoot only: at 0 every
/// spring is critically damped but just as fast. Values are explained in docs/MOTION.md.
/// </summary>
public sealed record MotionProfile
{
    public static readonly MotionProfile Default = new();

    /// <summary>0 to 1.</summary>
    public double Intensity { get; init; } = 1;

    /// <summary>No element changes place or size gradually; content cross-fades instead.</summary>
    public bool ReducedMotion { get; init; }

    public static MotionProfile From(IslandSettings settings, bool systemReducesMotion) => new()
    {
        Intensity = double.IsFinite(settings.AnimationIntensity) ? Math.Clamp(settings.AnimationIntensity, 0, 1) : 1,
        ReducedMotion = settings.ReducedMotion || systemReducesMotion,
    };

    public Spring Expand => Make(0.76, 0.42);
    public Spring Contract => Make(0.94, 0.36);
    public Spring Content => Make(0.86, 0.36);
    public Spring Hover => Make(0.80, 0.26);
    public Spring Pulse => Make(0.50, 0.30);
    public Spring Artwork => Make(0.70, 0.44);
    public Spring Text => Make(0.88, 0.36);

    /// <summary>Opacity must never overshoot, so fades ignore intensity.</summary>
    public Spring FadeIn => Spring.FromPeriod(1, TimeSpan.FromSeconds(0.24));
    public Spring FadeOut => Spring.FromPeriod(1, TimeSpan.FromSeconds(0.15));

    private Spring Make(double damping, double seconds) =>
        Spring.FromPeriod(1 - (1 - damping) * Math.Clamp(Intensity, 0, 1), TimeSpan.FromSeconds(seconds));
}
