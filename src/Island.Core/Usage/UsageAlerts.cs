namespace Island.Core.Usage;

/// <summary>Decides when to warn. Remembers one level per metric, so a restart does not repeat a warning.</summary>
internal sealed class UsageAlerts(Dictionary<string, AlertState>? saved = null)
{
    /// <summary>Providers report the same reset time with small differences. Real windows are at least an hour long.</summary>
    private static readonly TimeSpan SameWindow = TimeSpan.FromMinutes(10);
    /// <summary>Without a reset time, usage has to fall this far below a threshold before it can warn again.</summary>
    private const double Rearm = 5;

    public Dictionary<string, AlertState> State { get; } = saved?.Where(s => s.Value is not null).ToDictionary() ?? [];

    /// <summary>
    /// Returns the thresholds to announce. A jump past several announces only the highest one.
    /// </summary>
    public List<(UsageMetric Metric, int Threshold)> Evaluate(UsageSnapshot snapshot, IReadOnlyList<int> thresholds)
    {
        var crossed = new List<(UsageMetric, int)>();
        foreach (var metric in snapshot.Metrics)
        {
            if (metric.UsedPercent is not { } used) continue;
            var key = $"{snapshot.ProviderId}/{metric.Id}";
            int raised = State.TryGetValue(key, out var last) && InSameWindow(last.ResetsAt, metric.ResetsAt) ? last.Threshold : 0;
            if (metric.ResetsAt is null && used < raised - Rearm) raised = 0;
            int reached = thresholds.Where(t => t is > 0 and <= 100 && used >= t).DefaultIfEmpty(0).Max();
            if (reached > raised) crossed.Add((metric, reached));
            State[key] = new(metric.ResetsAt, Math.Max(reached, raised));
        }
        return crossed;
    }

    private static bool InSameWindow(DateTimeOffset? a, DateTimeOffset? b) =>
        a is { } x && b is { } y ? (x - y).Duration() <= SameWindow : a is null && b is null;
}

internal sealed record AlertState(DateTimeOffset? ResetsAt, int Threshold);
