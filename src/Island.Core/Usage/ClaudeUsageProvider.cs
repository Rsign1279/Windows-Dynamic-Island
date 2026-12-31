using System.Text.Json;
using Island.Core.Platform;

namespace Island.Core.Usage;

internal sealed record ClaudeWindow(double Percent, DateTimeOffset? ResetsAt, decimal? UsedUsd = null, decimal? LimitUsd = null);

internal sealed record ClaudeLimits(DateTimeOffset AsOf, Dictionary<string, ClaudeWindow> Windows);

/// <summary>
/// Subscription limits come from the JSON that Claude Code passes to a status line command
/// (https://code.claude.com/docs/en/statusline), forwarded by <c>island-hook statusline</c>.
/// Token counts come from the session logs on this PC. Claude Code's credentials are never touched.
/// </summary>
public sealed class ClaudeUsageProvider : IFileUsageProvider, IPushUsageProvider
{
    private const int MaxSessions = 64;
    private static readonly (string Id, string Label)[] Known =
        [("five_hour", "5-hour limit"), ("seven_day", "Weekly limit"), ("spend_limit", "Spend limit")];

    private sealed record Session(double? ApiMs, Dictionary<string, ClaudeWindow> Windows);

    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly StateFile<ClaudeLimits> _state;
    private readonly string _projects;
    private readonly TokenLog _log;
    private readonly Dictionary<string, Session> _sessions = [];
    private ClaudeLimits? _limits;
    private IReadOnlyList<UsageMetric> _tokens = [];

    /// <param name="stateFolder">Where the last reading is kept, so limits show right after a restart.</param>
    /// <param name="configFolder">Claude Code's own folder. Null uses CLAUDE_CONFIG_DIR or ~/.claude.</param>
    public ClaudeUsageProvider(string stateFolder, ILog log, TimeProvider? time = null, string? configFolder = null)
    {
        _time = time ?? TimeProvider.System;
        _state = new(Path.Combine(stateFolder, "usage-claude.json"), UsageJson.Default.ClaudeLimits, log);
        _limits = _state.Load() is { Windows: { } windows } saved ? saved with { Windows = windows.Where(w => w.Value is not null).ToDictionary() } : null;
        _projects = Path.Combine(configFolder ?? AgentFolder("CLAUDE_CONFIG_DIR", ".claude"), "projects");
        _log = new(() => TokenLog.List(_projects, "*.jsonl"), ["\"assistant\""u8.ToArray(), "\"usage\""u8.ToArray()], ParseLine);
    }

    public string Id => "claude-code";
    public string DisplayName => "Claude Code";
    public IReadOnlyList<string> WatchFolders => [_projects];
    public event Action<UsageSnapshot>? Pushed;

    internal static string AgentFolder(string variable, string name) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } dir
            ? dir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name);

    public Task<UsageSnapshot> FetchAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        int failed = _log.Scan(now, ct);
        lock (_gate)
        {
            _tokens = [.. _log.Metrics(now, _time.LocalTimeZone)];
            return Task.FromResult(Snapshot(now, failed));
        }
    }

    /// <inheritdoc cref="IngestStatusLine(JsonElement)"/>
    public bool IngestStatusLine(ReadOnlySpan<byte> json)
    {
        try
        {
            var reader = new Utf8JsonReader(json);
            using var doc = JsonDocument.ParseValue(ref reader);
            return IngestStatusLine(doc.RootElement);
        }
        catch (JsonException) { return false; }
    }

    /// <summary>
    /// Takes the status line payload of one session. Returns true when it held a newer reading.
    /// </summary>
    /// <remarks>
    /// The payload has no timestamp, and an idle session keeps repeating the limits of its last response. So a reading
    /// counts as new when the session's API time or the value itself has moved since that session's previous payload.
    /// The first payload of a session cannot be judged that way; it is taken unless it is behind what is known.
    /// </remarks>
    public bool IngestStatusLine(JsonElement payload)
    {
        if (payload.Obj("rate_limits") is not { } rateLimits) return false;
        var now = _time.GetUtcNow();
        var windows = new Dictionary<string, ClaudeWindow>();
        foreach (var (id, _) in Known)
        {
            if (rateLimits.Obj(id) is not { } w || w.Percent("used_percentage") is not { } percent) continue;
            var resets = w.UnixTime("resets_at");
            if (resets <= now) continue;
            windows[id] = new(percent, resets, w.Dec("used_usd"), w.Dec("limit_usd"));
        }
        if (windows.Count == 0) return false;
        var sessionId = payload.Str("session_id") ?? "";
        var apiMs = payload.Obj("cost")?.Num("total_api_duration_ms");

        UsageSnapshot snapshot;
        lock (_gate)
        {
            var previous = _sessions.GetValueOrDefault(sessionId);
            if (previous is null && _sessions.Count >= MaxSessions) _sessions.Clear();
            _sessions[sessionId] = new(apiMs, windows);

            var known = _limits?.Windows.Where(w => !(w.Value.ResetsAt <= now)).ToDictionary() ?? [];
            bool accepted = false, changed = false;
            foreach (var (id, window) in windows)
            {
                var current = known.GetValueOrDefault(id);
                bool isNew = previous is null
                    ? !IsBehind(window, current)
                    : apiMs != previous.ApiMs || window != previous.Windows.GetValueOrDefault(id);
                if (!isNew) continue;
                accepted = true;
                changed |= window != current;
                known[id] = window;
            }
            if (!accepted) return false;
            bool save = changed || now - _limits?.AsOf > TimeSpan.FromMinutes(5);
            _limits = new(now, known);
            if (save) _state.Save(_limits);
            snapshot = Snapshot(now, failedFiles: 0);
        }
        Pushed?.Invoke(snapshot);
        return true;
    }

    private static bool IsBehind(ClaudeWindow reading, ClaudeWindow? known)
    {
        if (known?.ResetsAt is not { } knownReset || reading.ResetsAt is not { } reset) return false;
        var later = reset - knownReset;
        return later.Duration() <= TimeSpan.FromMinutes(10) ? reading.Percent < known.Percent : later < TimeSpan.Zero;
    }

    private UsageSnapshot Snapshot(DateTimeOffset now, int failedFiles)
    {
        var metrics = new List<UsageMetric>();
        foreach (var (id, label) in Known)
        {
            if (_limits?.Windows.GetValueOrDefault(id) is not { } w) continue;
            metrics.Add(id != "spend_limit"
                ? new(id, label, MetricKind.SubscriptionWindow, MetricConfidence.Verified, w.Percent, ResetsAt: w.ResetsAt)
                : new(id, label, MetricKind.ApiCost, MetricConfidence.Estimated, w.Percent, w.UsedUsd, "USD", w.ResetsAt,
                    w is { UsedUsd: { } used, LimitUsd: { } limit } ? $"About ${used:N2} of ${limit:N2}" : "Estimated by your gateway"));
        }
        bool hasLimits = metrics.Count > 0;
        metrics.AddRange(_tokens);
        bool detected = metrics.Count > 0 || Directory.Exists(_projects);
        return new(Id, DisplayName, detected ? ProviderStatus.Ok : ProviderStatus.NotDetected, metrics,
            hasLimits ? _limits!.AsOf : detected ? now : null,
            "Claude Code status line and session logs on this PC",
            !detected ? "Claude Code was not found on this PC."
            : failedFiles > 0 ? $"{failedFiles} session logs could not be read, so token counts may be low."
            : !hasLimits ? "Limits appear once the Claude Code status line is connected in Settings, on a Pro, Max or Ultra plan."
            : null);
    }

    /// <summary>
    /// The log format is internal to Claude Code and may change between versions
    /// (https://code.claude.com/docs/en/sessions), so anything unexpected is skipped.
    /// </summary>
    private static (string, TokenUse)? ParseLine(JsonElement line)
    {
        if (line.Str("type") != "assistant" || line.Time("timestamp") is not { } at) return null;
        if (line.Obj("message") is not { } message || message.Obj("usage") is not { } usage) return null;
        if (message.Str("id") is not { } id) return null;
        return ($"{id}:{line.Str("requestId")}", new(at,
            (long)((usage.Num("input_tokens") ?? 0) + (usage.Num("cache_creation_input_tokens") ?? 0)),
            (long)(usage.Num("cache_read_input_tokens") ?? 0),
            (long)(usage.Num("output_tokens") ?? 0)));
    }
}
