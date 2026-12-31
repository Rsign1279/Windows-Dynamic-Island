namespace Island.Core.Usage;

public enum MetricConfidence { Verified, Estimated, Unavailable }

public enum ProviderStatus { Ok, NotDetected, AuthenticationRequired, RateLimited, Offline, Error, Unsupported }

/// <summary>Kept distinct on purpose: a subscription allowance is not a token count or an API bill.</summary>
public enum MetricKind { SubscriptionWindow, Tokens, ApiCost, Credits }

public sealed record UsageMetric(
    string Id,
    string Label,
    MetricKind Kind,
    MetricConfidence Confidence,
    double? UsedPercent = null,
    decimal? Value = null,
    string? Unit = null,
    DateTimeOffset? ResetsAt = null,
    string? Note = null);

/// <param name="AsOf">When the provider produced the data, not when Island read it.</param>
/// <param name="Source">Plain description of where the numbers come from, shown in the UI.</param>
public sealed record UsageSnapshot(
    string ProviderId,
    string DisplayName,
    ProviderStatus Status,
    IReadOnlyList<UsageMetric> Metrics,
    DateTimeOffset? AsOf,
    string Source,
    string? Message = null)
{
    /// <summary>A reading from the future is not current either: the clock was wrong then, or is now.</summary>
    public bool IsStale(DateTimeOffset now, TimeSpan maxAge) => AsOf is not { } at || (now - at).Duration() > maxAge;
}

/// <summary>Add a provider by implementing this and registering it; the UI needs no change.</summary>
public interface IUsageProvider
{
    string Id { get; }
    string DisplayName { get; }
    /// <summary>Must not throw for expected failures; report them through <see cref="UsageSnapshot.Status"/>.</summary>
    Task<UsageSnapshot> FetchAsync(CancellationToken ct);
}

public interface IUsageService
{
    IReadOnlyList<UsageSnapshot> Snapshots { get; }
    event Action? Changed;
    /// <summary>Raised once per metric, threshold and reset window.</summary>
    event Action<UsageSnapshot, UsageMetric, int>? ThresholdCrossed;
    Task RefreshAsync(CancellationToken ct = default);
}
