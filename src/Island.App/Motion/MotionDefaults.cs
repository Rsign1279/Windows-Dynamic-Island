using System.Diagnostics;
using Island.Core.Motion;

namespace Island.App.Motion;

/// <summary>Process-wide motion preferences. The shell sets the profile when settings change; every helper reads it when it starts a motion.</summary>
public static class MotionDefaults
{
    private static readonly long Origin = Stopwatch.GetTimestamp();

    public static MotionProfile Profile { get; set; } = MotionProfile.Default;

    internal static TimeSpan Now => Stopwatch.GetElapsedTime(Origin);
}
