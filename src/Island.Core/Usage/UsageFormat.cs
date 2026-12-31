using System.Globalization;
using Island.Core.Activities;

namespace Island.Core.Usage;

/// <summary>Payload of a usage warning activity.</summary>
public sealed record UsageWarning(UsageSnapshot Snapshot, UsageMetric Metric);

/// <summary>Rules and wording shared by the views. Kept here so they can be tested without a UI.</summary>
public static class UsageFormat
{
    /// <summary>A reading older than this is labelled stale. Agents only report limits while they are in use.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(1);

    /// <summary>
    /// Drops what is no longer true: once a window has reset, its old percentage says nothing about the new one.
    /// </summary>
    public static UsageSnapshot At(UsageSnapshot s, DateTimeOffset now) =>
        !s.Metrics.Any(m => Expired(m, now)) ? s : s with
        {
            Metrics = [.. s.Metrics.Select(m => !Expired(m, now) ? m : m with
            {
                UsedPercent = null, Value = null, ResetsAt = null,
                Confidence = MetricConfidence.Unavailable, Note = "Reset since the last reading",
            })],
        };

    private static bool Expired(UsageMetric m, DateTimeOffset now) => m.ResetsAt <= now;

    /// <summary>The metric for the one-line summary: the limit closest to running out, else the first with a value.</summary>
    public static UsageMetric? Headline(UsageSnapshot s) =>
        s.Metrics.Where(m => m.UsedPercent is not null).MaxBy(m => m.UsedPercent)
        ?? s.Metrics.FirstOrDefault(m => m.Value is not null);

    /// <summary>Whether the provider belongs in the main list or among those not connected.</summary>
    public static bool IsConnected(UsageSnapshot s) =>
        s.Metrics.Count > 0 || s.Status is ProviderStatus.Ok or ProviderStatus.RateLimited or ProviderStatus.Offline or ProviderStatus.Error;

    /// <summary>State in words, so that color is never the only signal.</summary>
    public static string State(UsageSnapshot s, DateTimeOffset now) => s.Status switch
    {
        ProviderStatus.NotDetected => "Not detected",
        ProviderStatus.AuthenticationRequired => "Not connected",
        ProviderStatus.Unsupported => "Not supported",
        _ when s.Metrics.Count == 0 => s.Status switch
        {
            ProviderStatus.RateLimited => "Rate limited",
            ProviderStatus.Offline => "Offline",
            ProviderStatus.Error => "Unavailable",
            _ => "No data yet",
        },
        ProviderStatus.Ok when !s.IsStale(now, StaleAfter) => "Current",
        _ => "Stale",
    };

    public static string Confidence(UsageMetric m) => m.Confidence.ToString();

    /// <summary>Rounds down, so that a limit is never shown as reached before it is.</summary>
    public static string Percent(double p) => p is > 0 and < 1 ? "<1%" : $"{Math.Floor(p):0}%";

    public static string Value(UsageMetric m, CultureInfo? culture = null)
    {
        if (m.UsedPercent is { } p) return Percent(p);
        if (m.Value is not { } v) return "Unavailable";
        return m.Unit switch
        {
            "USD" => "$" + v.ToString("N2", culture),
            "tokens" => Count(v, culture),
            { } unit => $"{v.ToString("#,0.##", culture)} {unit}",
            null => v.ToString("#,0.##", culture),
        };
    }

    public static string Count(decimal n, CultureInfo? culture = null) => n switch
    {
        >= 999_950_000 => (n / 1_000_000_000).ToString("0.0", culture) + "B",
        >= 999_950 => (n / 1_000_000).ToString("0.0", culture) + "M",
        >= 1_000 => (n / 1_000).ToString("0.0", culture) + "K",
        _ => n.ToString("0", culture),
    };

    public static string? Resets(UsageMetric m, DateTimeOffset now, TimeZoneInfo? zone = null, CultureInfo? culture = null)
    {
        if (m.ResetsAt is not { } at || at <= now) return null;
        var left = at - now;
        if (left < TimeSpan.FromMinutes(1)) return "Resets in under a minute";
        if (left < TimeSpan.FromHours(1)) return $"Resets in {left.Minutes}m";
        if (left < TimeSpan.FromDays(1)) return $"Resets in {left.Hours}h {left.Minutes}m";
        var local = TimeZoneInfo.ConvertTime(at, zone ?? TimeZoneInfo.Local);
        return left < TimeSpan.FromDays(6)
            ? "Resets " + local.ToString("ddd ", culture) + local.ToString("t", culture)
            : "Resets " + local.ToString("d MMM", culture);
    }

    public static string? Updated(UsageSnapshot s, DateTimeOffset now)
    {
        if (s.AsOf is not { } at) return null;
        var age = now - at;
        if (age < -StaleAfter) return null;
        if (age < TimeSpan.FromMinutes(1)) return "Updated just now";
        if (age < TimeSpan.FromHours(1)) return $"Updated {(int)age.TotalMinutes} min ago";
        if (age < TimeSpan.FromDays(1)) return $"Updated {(int)age.TotalHours} h ago";
        return $"Updated {(int)age.TotalDays} d ago";
    }

    /// <summary>The activity to post when <see cref="IUsageService.ThresholdCrossed"/> is raised.</summary>
    public static Activity Warning(UsageSnapshot s, UsageMetric m, DateTimeOffset now) => new(
        $"usage:{s.ProviderId}:{m.Id}", ActivityKind.Usage, ActivityPriority.UsageWarning, IslandSize.Peek,
        $"{s.DisplayName} at {Percent(m.UsedPercent ?? 0)}",
        Resets(m, now) is { } resets ? $"{m.Label} · {resets}" : m.Label,
        TimeSpan.FromSeconds(8), new UsageWarning(s, m));
}
