namespace Island.Core.Motion;

/// <summary>
/// Writes <see cref="Spring.Evaluate"/> as a Windows Composition expression, so that the compositor thread runs
/// exactly the curve the UI thread calculates with. The starting position is the compositor's own
/// (this.StartingValue), which keeps an interrupted motion free of jumps however late the change reaches it.
/// </summary>
public static class SpringExpression
{
    /// <param name="time">Expression for the seconds since the motion began, e.g. "s.xTime".</param>
    public static string Build(Spring spring, string time)
    {
        const string e = "2.7182818";
        const string d = "(this.StartingValue * Gain + Shift - Goal)";
        const string b = $"(Speed + Decay * {d})";
        var motion = spring switch
        {
            { IsUnderdamped: true } => $"Pow({e}, -Decay * {time}) * ({d} * Cos(Split * {time}) + {b} / Split * Sin(Split * {time}))",
            { IsCritical: true } => $"Pow({e}, -Decay * {time}) * ({d} + {b} * {time})",
            _ => $"0.5 * (({d} + {b} / Split) * Pow({e}, (Split - Decay) * {time}) + ({d} - {b} / Split) * Pow({e}, -(Split + Decay) * {time}))",
        };
        return $"{time} >= End ? Goal : Goal + {motion}";
    }

    /// <param name="end">Seconds after which the value is exactly the target.</param>
    /// <param name="gain">With <paramref name="shift"/>, the unit change of <see cref="SpringTrack.Rebase"/>.</param>
    public static (string Name, float Value)[] Parameters(SpringTrack track, double end, double gain = 1, double shift = 0) =>
    [
        ("Goal", (float)track.Target),
        ("Speed", (float)track.StartVelocity),
        ("Decay", (float)track.Spring.Decay),
        ("Split", (float)track.Spring.Split),
        ("End", (float)end),
        ("Gain", (float)gain),
        ("Shift", (float)shift),
    ];
}
