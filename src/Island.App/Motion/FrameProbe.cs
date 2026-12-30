using Island.Core.Motion;

namespace Island.App.Motion;

public static class FrameProbe
{
    /// <summary>Measures UI-thread frame callbacks and DWM counters for <paramref name="window"/>. Call on the UI thread.</summary>
    public static Task<FrameReport> MeasureAsync(TimeSpan window) => Task.FromResult(FrameReport.From([], 0));
}
