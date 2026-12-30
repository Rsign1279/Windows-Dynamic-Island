using System.Text.Json;
using Island.Core.Platform;

namespace Island.Core.Usage;

/// <summary>
/// GET https://openrouter.ai/api/v1/key, documented at
/// https://openrouter.ai/docs/api/api-reference/api-keys/get-current-key; fields checked against
/// OpenRouterTeam/typescript-sdk src/models/operations/getcurrentkey.ts.
/// </summary>
public sealed class OpenRouterUsageProvider(HttpClient http, ICredentialStore keys, TimeProvider time, ILog log)
    : HttpUsageProvider(http, keys, time, log)
{
    public override string Id => "openrouter";
    public override string DisplayName => "OpenRouter";
    public override string KeyHelp => "Add the OpenRouter API key you use. Only that key's own usage is read.";
    protected override string Source => "OpenRouter API, for the key you added";

    protected override async Task<IReadOnlyList<UsageMetric>> ReadAsync(string key, CancellationToken ct)
    {
        using var doc = await GetAsync("https://openrouter.ai/api/v1/key", key, ct);
        if (doc.RootElement.Obj("data") is not { } data) throw new JsonException();

        var metrics = new List<UsageMetric>();
        if (data.Dec("limit") is > 0 and var limit && data.Dec("limit_remaining") is { } remaining)
        {
            var used = Math.Max(0, limit - remaining);
            metrics.Add(new("limit", "Key limit", MetricKind.Credits, MetricConfidence.Verified,
                (double)(used / limit * 100), used, "USD", NextReset(data.Str("limit_reset")), $"${used:N2} of ${limit:N2}"));
        }
        foreach (var (id, label) in (ReadOnlySpan<(string, string)>)[("usage_daily", "Today (UTC)"), ("usage_weekly", "This week"), ("usage_monthly", "This month")])
            if (data.Dec(id) is { } spent)
                metrics.Add(new(id, label, MetricKind.ApiCost, MetricConfidence.Verified, Value: spent, Unit: "USD"));
        return metrics.Count > 0 ? metrics : throw new JsonException();
    }

    /// <summary>"Resets happen automatically at midnight UTC, and weeks are Monday through Sunday" (createkeys.ts).</summary>
    private DateTimeOffset? NextReset(string? period)
    {
        var today = new DateTimeOffset(Now.UtcDateTime.Date, TimeSpan.Zero);
        return period switch
        {
            "daily" => today.AddDays(1),
            "weekly" => today.AddDays(7 - ((int)today.DayOfWeek + 6) % 7),
            "monthly" => today.AddDays(1 - today.Day).AddMonths(1),
            _ => null,
        };
    }
}
