using System.Text.Json;

namespace Island.Core.Usage;

/// <summary>
/// Token counts from Gemini CLI's session files, documented in google-gemini/gemini-cli docs/cli/session-management.md;
/// format in packages/core/src/services/chatRecordingTypes.ts. The CLI does not store its quota, so none is shown.
/// </summary>
public sealed class GeminiUsageProvider : IFileUsageProvider
{
    private readonly TimeProvider _time;
    private readonly string _sessions;
    private readonly TokenLog _log;

    /// <param name="home">Gemini CLI's own folder. Null uses ~/.gemini.</param>
    public GeminiUsageProvider(TimeProvider? time = null, string? home = null)
    {
        _time = time ?? TimeProvider.System;
        _sessions = Path.Combine(home ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini"), "tmp");
        _log = new(() => TokenLog.List(_sessions, "*.jsonl"), ["\"gemini\""u8.ToArray(), "\"tokens\""u8.ToArray()], ParseLine);
    }

    public string Id => "gemini-cli";
    public string DisplayName => "Gemini CLI";
    public IReadOnlyList<string> WatchFolders => [_sessions];

    public Task<UsageSnapshot> FetchAsync(CancellationToken ct)
    {
        const string source = "Gemini CLI session files on this PC";
        if (!Directory.Exists(_sessions))
            return Task.FromResult(new UsageSnapshot(Id, DisplayName, ProviderStatus.NotDetected, [], null, source, "Gemini CLI was not found on this PC."));
        var now = _time.GetUtcNow();
        int failed = _log.Scan(now, ct);
        return Task.FromResult(new UsageSnapshot(Id, DisplayName, ProviderStatus.Ok, [.. _log.Metrics(now, _time.LocalTimeZone)], now, source,
            failed > 0 ? $"{failed} session files could not be read, so token counts may be low."
            : "Gemini CLI does not store its quota, so only tokens are shown."));
    }

    private static (string, TokenUse)? ParseLine(JsonElement line)
    {
        if (line.Str("type") != "gemini" || line.Str("id") is not { } id || line.Time("timestamp") is not { } at) return null;
        if (line.Obj("tokens") is not { } tokens) return null;
        // promptTokenCount includes the cached part.
        double cached = tokens.Num("cached") ?? 0;
        return (id, new(at,
            (long)((tokens.Num("input") ?? 0) - cached + (tokens.Num("tool") ?? 0)), (long)cached,
            (long)((tokens.Num("output") ?? 0) + (tokens.Num("thoughts") ?? 0))));
    }
}
