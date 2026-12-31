using System.Net;
using System.Text.Json;
using Island.Core.Platform;

namespace Island.Core.Usage;

/// <summary>
/// GET /users/{username}/settings/billing/ai_credit/usage, documented at https://docs.github.com/en/rest/billing/usage.
/// The report has no allowance, so there is no percentage.
/// </summary>
public sealed class CopilotUsageProvider(HttpClient http, ICredentialStore keys, TimeProvider time, ILog log)
    : HttpUsageProvider(http, keys, time, log)
{
    private string? _login;

    public override string Id => "github-copilot";
    public override string DisplayName => "GitHub Copilot";
    public override string KeyHelp => "Add a fine-grained GitHub token with only the account permission \"Plan: read\".";
    protected override string Source => "GitHub billing API, with the token you added";

    public override void SetKey(string? key)
    {
        base.SetKey(key);
        _login = null;
    }

    protected override string? Refusal(HttpStatusCode code) => code switch
    {
        HttpStatusCode.Unauthorized => "GitHub did not accept the token. It may have expired.",
        HttpStatusCode.Forbidden or HttpStatusCode.NotFound =>
            "GitHub has no personal Copilot usage for this token. It needs \"Plan: read\", and a plan paid by an organization is not included.",
        _ => null,
    };

    protected override async Task<IReadOnlyList<UsageMetric>> ReadAsync(string key, CancellationToken ct)
    {
        if (_login is null)
        {
            using var user = await GetAsync("https://api.github.com/user", key, ct);
            _login = user.RootElement.Str("login") ?? throw new JsonException();
        }
        var now = Now.UtcDateTime;
        using var report = await GetAsync(
            $"https://api.github.com/users/{Uri.EscapeDataString(_login)}/settings/billing/ai_credit/usage?year={now.Year}&month={now.Month}", key, ct);
        if (report.RootElement.ValueKind != JsonValueKind.Object || !report.RootElement.TryGetProperty("usageItems", out var items) || items.ValueKind != JsonValueKind.Array) throw new JsonException();

        decimal credits = 0, billed = 0;
        foreach (var item in items.EnumerateArray())
        {
            if (string.Equals(item.Str("unitType"), "ai-credits", StringComparison.OrdinalIgnoreCase)) credits += item.Dec("grossQuantity") ?? 0;
            billed += item.Dec("netAmount") ?? 0;
        }
        return
        [
            new("credits", "This month", MetricKind.Credits, MetricConfidence.Verified, Value: credits, Unit: "AI credits",
                ResetsAt: new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1), Note: "GitHub does not report your allowance"),
            new("billed", "Billed this month", MetricKind.ApiCost, MetricConfidence.Verified, Value: billed, Unit: "USD"),
        ];
    }
}
