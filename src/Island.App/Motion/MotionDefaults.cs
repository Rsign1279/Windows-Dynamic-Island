using System.Diagnostics;
using Island.Core.Motion;

namespace Island.App.Motion;

/// <summary>Process-wide motion preferences. The shell sets the profile when settings change; every helper reads it when it starts a motion.</summary>
public static class MotionDefaults
{
    private static readonly long Origin = Stopwatch.GetTimestamp();

    public static MotionProfile Profile
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            ProfileChanged?.Invoke();
        }
    } = MotionProfile.Default;

    /// <summary>For motion that is already running and would otherwise never look at the profile again. Raised on the UI thread.</summary>
    internal static event Action? ProfileChanged;

    internal static TimeSpan Now => Stopwatch.GetElapsedTime(Origin);
}
