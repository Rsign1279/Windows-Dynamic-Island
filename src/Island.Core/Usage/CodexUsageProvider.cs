using System.Text.Json;

namespace Island.Core.Usage;

/// <summary>
/// Reads the session logs ("rollouts") that Codex writes under CODEX_HOME/sessions. Codex records the limits the
/// server reported after each response. Format: openai/codex, codex-rs/protocol/src/protocol.rs (TokenCountEvent,
/// RateLimitSnapshot, TokenUsageRecord) and codex-rs/history. Codex's credentials are never touched.
/// </summary>
public sealed class CodexUsageProvider : IFileUsageProvider
{
    private const int RecentFiles = 8;
    private const int MaxTail = 8 * 1024 * 1024;
    private const string MainLimit = "codex";
    private static readonly byte[] TokenCount = "\"token_count\""u8.ToArray();

    private sealed record Reading(DateTimeOffset At, IReadOnlyList<UsageMetric> Metrics);

    private readonly TimeProvider _time;
    private readonly string _sessions;
    private readonly TokenLog _log;
    private readonly Dictionary<string, (long Length, Dictionary<string, Reading> Limits)> _read = [];

    /// <param name="home">Codex's own folder. Null uses CODEX_HOME or ~/.codex.</param>
    public CodexUsageProvider(TimeProvider? time = null, string? home = null)
    {
        _time = time ?? TimeProvider.System;
        _sessions = Path.Combine(home ?? ClaudeUsageProvider.AgentFolder("CODEX_HOME", ".codex"), "sessions");
        _log = new(Files, ["\"token_usage_record\""u8.ToArray()], ParseUsage);
    }

    public string Id => "codex";
    public string DisplayName => "Codex";
    public IReadOnlyList<string> WatchFolders => [_sessions];

    private IEnumerable<FileInfo> Files() => TokenLog.List(_sessions, "rollout-*.jsonl");

    public Task<UsageSnapshot> FetchAsync(CancellationToken ct)
    {
        const string source = "Codex session logs on this PC";
        if (!Directory.Exists(_sessions))
            return Task.FromResult(new UsageSnapshot(Id, DisplayName, ProviderStatus.NotDetected, [], null, source, "Codex was not found on this PC."));

        var now = _time.GetUtcNow();
        var limits = Limits(now, ct);
        int failed = _log.Scan(now, ct);
        // The main limit first, then any model-specific ones.
        var metrics = limits.OrderBy(l => l.Key != MainLimit).ThenBy(l => l.Key, StringComparer.Ordinal)
            .SelectMany(l => l.Value.Metrics).ToList();
        DateTimeOffset? asOf = metrics.Count > 0 ? limits.Values.Max(l => l.At) : now;
        bool hasLimits = metrics.Count > 0;
        metrics.AddRange(_log.Metrics(now, _time.LocalTimeZone));
        return Task.FromResult(new UsageSnapshot(Id, DisplayName, ProviderStatus.Ok, metrics, asOf, source,
            failed > 0 ? $"{failed} session logs could not be read, so token counts may be low."
            : hasLimits ? null : "Limits appear after the next Codex response on a ChatGPT plan."));
    }

    private Dictionary<string, Reading> Limits(DateTimeOffset now, CancellationToken ct)
    {
        var recent = Files().OrderByDescending(f => f.LastWriteTimeUtc > f.CreationTimeUtc ? f.LastWriteTimeUtc : f.CreationTimeUtc)
            .Take(RecentFiles).ToList();
        var latest = new Dictionary<string, Reading>();
        foreach (var file in recent)
        {
            foreach (var (id, reading) in ReadLimits(file, now, ct))
                if (!latest.TryGetValue(id, out var seen) || reading.At > seen.At) latest[id] = reading;
        }
        foreach (var gone in _read.Keys.Except(recent.Select(f => f.FullName)).ToList()) _read.Remove(gone);
        return latest;
    }

    private Dictionary<string, Reading> ReadLimits(FileInfo file, DateTimeOffset now, CancellationToken ct)
    {
        var limits = new Dictionary<string, Reading>();
        try
        {
            file.Refresh();
            if (_read.TryGetValue(file.FullName, out var done) && done.Length == file.Length) return done.Limits;
            JsonLines.ReadBackwards(file.FullName, MaxTail, line =>
            {
                if (line.Span.IndexOf(TokenCount) < 0) return false;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    if (Parse(doc.RootElement, now) is var (id, reading)) limits.TryAdd(id, reading);
                }
                catch (JsonException) { }
                return limits.ContainsKey(MainLimit);
            }, ct);
            _read[file.FullName] = (file.Length, limits);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // another recent file may do
        return limits;
    }

    private static (string, Reading)? Parse(JsonElement line, DateTimeOffset now)
    {
        if (line.Str("type") != "event_msg" || line.Obj("payload") is not { } payload || payload.Str("type") != "token_count") return null;
        if (payload.Obj("rate_limits") is not { } limits || line.Time("timestamp") is not { } at || at > now.AddMinutes(10)) return null;

        var id = limits.Str("limit_id", 64) ?? MainLimit;
        var prefix = id == MainLimit ? "" : (limits.Str("limit_name", 40) ?? id) + " ";
        var metrics = new List<UsageMetric>();
        foreach (var slot in (ReadOnlySpan<string>)["primary", "secondary"])
        {
            if (limits.Obj(slot) is not { } window || window.Percent("used_percent") is not { } percent) continue;
            var minutes = window.Num("window_minutes");
            // Without a reset time the window's length still bounds how long the reading can hold.
            var resets = window.UnixTime("resets_at") ?? (minutes is > 0 and < 1_000_000 ? at.AddMinutes(minutes.Value) : null);
            var label = prefix + WindowLabel(minutes);
            metrics.Add(new($"{id}:{slot}", prefix.Length > 0 ? label : char.ToUpperInvariant(label[0]) + label[1..],
                MetricKind.SubscriptionWindow, MetricConfidence.Verified, percent, ResetsAt: resets));
        }
        if (limits.Obj("individual_limit") is { } spend && spend.DecStr("used") is { } used && spend.DecStr("limit") is { } limit
            && spend.Num("remaining_percent") is { } remaining and >= 0 and <= 100)
        {
            var unit = spend.Str("unit") == "usd" ? "USD" : "credits";
            metrics.Add(new($"{id}:spend", prefix + "Spend limit", MetricKind.Credits, MetricConfidence.Verified,
                100 - remaining, used, unit, spend.UnixTime("resets_at"), $"{used:#,0.##} of {limit:#,0.##} {unit}"));
        }
        if (limits.Obj("credits") is { } credits && credits.Bool("has_credits") && !credits.Bool("unlimited") && credits.DecStr("balance") is { } balance)
            metrics.Add(new($"{id}:credits", prefix + "Credits left", MetricKind.Credits, MetricConfidence.Verified, Value: balance, Unit: "credits"));
        return metrics.Count > 0 ? (id, new(at, metrics)) : null;
    }

    private static string WindowLabel(double? minutes) => minutes switch
    {
        10080 => "weekly limit",
        >= 40000 and <= 45000 => "monthly limit",
        >= 1440 and var m when m % 1440 == 0 => $"{m / 1440:0}-day limit",
        >= 60 and var m when m % 60 == 0 => $"{m / 60:0}-hour limit",
        > 0 and var m => $"{m:0}-minute limit",
        _ => "limit",
    };

    /// <summary>One record per response, so nothing has to be derived from running totals. Older versions lack it.</summary>
    private static (string, TokenUse)? ParseUsage(JsonElement line)
    {
        if (line.Str("type") != "token_usage_record" || line.Time("timestamp") is not { } at) return null;
        if (line.Obj("payload") is not { } payload || payload.Obj("usage") is not { } usage || payload.Str("response_id") is not { } id) return null;
        // Codex counts cached input inside input_tokens.
        double input = usage.Num("input_tokens") ?? 0, cached = usage.Num("cached_input_tokens") ?? 0;
        return (id, new(at, (long)(input - cached), (long)cached, (long)(usage.Num("output_tokens") ?? 0)));
    }
}
