namespace Island.Core.Motion;

/// <summary>Decisions of the transitions that do not need a compositor.</summary>
public static class MotionRules
{
    /// <summary>Below this opacity a layer may change its content or place without the eye catching it.</summary>
    public const double BarelyVisible = 0.35;

    /// <summary>
    /// The radius to spring to. A pill keeps a radius of at least twice what it needs, and the drawn radius is
    /// limited to half the height, so it stays a perfect pill while its height moves or overshoots.
    /// </summary>
    public static double RadiusTarget(double height, double cornerRadius) => cornerRadius >= height / 2 ? Math.Max(height, cornerRadius) : cornerRadius;

    /// <summary>The radius that is drawn. MorphSurface runs the same rule as an expression.</summary>
    public static double DrawnRadius(double width, double height, double radius) => Math.Max(0, Math.Min(radius, Math.Min(width, height) / 2));

    /// <summary>
    /// Picks the layer for new content while others may still be moving. Returns <paramref name="current"/> when that
    /// one has barely appeared: its content is then replaced in place, so quick skips neither queue nor flash.
    /// </summary>
    /// <param name="current">The layer that is shown or arriving; -1 before the first.</param>
    public static int PickLayer(ReadOnlySpan<double> opacities, int current)
    {
        if (current >= 0 && opacities[current] < BarelyVisible) return current;
        var best = -1;
        for (var i = 0; i < opacities.Length; i++)
            if (i != current && (best < 0 || opacities[i] < opacities[best])) best = i;
        return best < 0 ? current : best;
    }
}
