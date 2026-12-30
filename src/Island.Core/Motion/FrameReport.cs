namespace Island.Core.Motion;

/// <summary>Counter changes reported by DWM for the whole desktop during the measurement.</summary>
public sealed record DwmFrameCounters(double RefreshHz, long Refreshes, long FramesLate, long FramesDropped, long FramesMissed);

/// <summary>Statistics over the intervals between UI-thread frame callbacks, in milliseconds.</summary>
/// <param name="MissedVsyncs">Refreshes that passed without a UI-thread callback; not frames the compositor dropped.</param>
public sealed record FrameReport(int Count, double MeanMs, double P95Ms, double MaxMs, int MissedVsyncs, double RefreshMs, DwmFrameCounters? Dwm)
{
    /// <param name="refreshMs">Display refresh period; when 0 or less, the median interval is used instead.</param>
    public static FrameReport From(IReadOnlyCollection<double> intervalsMs, double refreshMs, DwmFrameCounters? dwm = null)
    {
        var sorted = intervalsMs.Where(i => double.IsFinite(i) && i >= 0).Order().ToArray();
        if (sorted.Length == 0) return new(0, 0, 0, 0, 0, Math.Max(refreshMs, 0), dwm);
        if (!(refreshMs > 0)) refreshMs = sorted[sorted.Length / 2];
        var missed = refreshMs > 0 ? sorted.Sum(i => Math.Max(0, Math.Round(i / refreshMs) - 1)) : 0;
        return new(
            sorted.Length, sorted.Average(), sorted[(int)Math.Ceiling(sorted.Length * 0.95) - 1], sorted[^1],
            (int)Math.Min(missed, int.MaxValue), refreshMs, dwm);
    }
}
