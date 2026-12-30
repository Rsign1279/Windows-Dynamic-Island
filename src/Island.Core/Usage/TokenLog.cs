using System.Text.Json;

namespace Island.Core.Usage;

/// <param name="Input">New input, including input written to the cache.</param>
/// <param name="CacheRead">Input served from the cache. Kept apart because it dwarfs everything else.</param>
internal readonly record struct TokenUse(DateTimeOffset At, long Input, long CacheRead, long Output);

internal readonly record struct TokenTotals(long Input, long CacheRead, long Output)
{
    public long Total => Input + Output;
}

/// <summary>Returns the response's unique key and its usage, or null when the line is not a usage record.</summary>
internal delegate (string Key, TokenUse Use)? TokenLineParser(JsonElement line);

/// <summary>
/// Sums the token usage that an agent wrote to its session logs in the last day. Each file is read once and then
/// only from where the previous scan stopped. Agents repeat a response's usage (one line per content block, copies
/// in resumed sessions), so entries are kept per response, not per line.
/// </summary>
internal sealed class TokenLog(Func<IEnumerable<FileInfo>> files, byte[][] requiredText, TokenLineParser parse)
{
    /// <summary>Covers "today" even on a 25-hour day.</summary>
    private static readonly TimeSpan Retention = TimeSpan.FromHours(26);
    private const long MaxPlausible = 1_000_000_000;

    private readonly Dictionary<string, long> _offsets = [];
    private readonly Dictionary<string, TokenUse> _responses = [];

    /// <summary>True once any usage record has been read, so "0 today" can be told from "not recorded".</summary>
    public bool HasRecords { get; private set; }

    /// <returns>The number of files that could not be read.</returns>
    public int Scan(DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = now - Retention;
        int failed = 0;
        var present = new HashSet<string>();
        foreach (var file in files())
        {
            ct.ThrowIfCancellationRequested();
            // Windows updates the times in a directory listing only when a writer closes the file,
            // so ask again for anything that might be a long-running session.
            if (Newest(file) < now.UtcDateTime.AddDays(-7)) continue;
            try
            {
                file.Refresh();
                if (!file.Exists || file.LastWriteTimeUtc < cutoff.UtcDateTime) continue;
                present.Add(file.FullName);
                long offset = _offsets.GetValueOrDefault(file.FullName);
                if (file.Length == offset) continue;
                _offsets[file.FullName] = JsonLines.ReadFrom(file.FullName, offset, line => Add(line, cutoff, now), ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed++; }
        }
        foreach (var gone in _offsets.Keys.Where(k => !present.Contains(k)).ToList()) _offsets.Remove(gone);
        foreach (var old in _responses.Where(r => r.Value.At < cutoff).Select(r => r.Key).ToList()) _responses.Remove(old);
        return failed;
    }

    public TokenTotals Since(DateTimeOffset start)
    {
        long input = 0, cache = 0, output = 0;
        foreach (var use in _responses.Values)
        {
            if (use.At < start) continue;
            input += use.Input;
            cache += use.CacheRead;
            output += use.Output;
        }
        return new(input, cache, output);
    }

    /// <summary>The metrics every log-based provider shows.</summary>
    public IEnumerable<UsageMetric> Metrics(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!HasRecords) yield break;
        var local = TimeZoneInfo.ConvertTime(now, zone).Date;
        yield return Metric("tokens_today", "Today", Since(new DateTimeOffset(local, zone.GetUtcOffset(local))));
        yield return Metric("tokens_5h", "Last 5 hours", Since(now.AddHours(-5)));
    }

    private static UsageMetric Metric(string id, string label, TokenTotals t) => new(
        id, label, MetricKind.Tokens, MetricConfidence.Verified, Value: t.Total, Unit: "tokens",
        Note: t.CacheRead > 0 ? $"This PC only, plus {UsageFormat.Count(t.CacheRead)} read from cache" : "This PC only");

    private void Add(ReadOnlyMemory<byte> line, DateTimeOffset cutoff, DateTimeOffset now)
    {
        foreach (var text in requiredText)
            if (line.Span.IndexOf(text) < 0) return;
        try
        {
            using var doc = JsonDocument.Parse(line);
            if (parse(doc.RootElement) is not var (key, use)) return;
            if (!Plausible(use.Input) || !Plausible(use.CacheRead) || !Plausible(use.Output)) return;
            HasRecords = true;
            if (use.At < cutoff || use.At > now.AddMinutes(10)) return;
            // The output count grows while a response streams; the largest is the final one.
            if (!_responses.TryGetValue(key, out var seen) || use.Output > seen.Output) _responses[key] = use;
        }
        catch (JsonException) { } // corrupt line; the next one is independent
    }

    private static bool Plausible(long n) => n is >= 0 and <= MaxPlausible;
    private static DateTime Newest(FileInfo f) => f.LastWriteTimeUtc > f.CreationTimeUtc ? f.LastWriteTimeUtc : f.CreationTimeUtc;

    /// <summary>Lists files without following links or failing on folders that cannot be read.</summary>
    public static IEnumerable<FileInfo> List(string root, string pattern) => !Directory.Exists(root) ? [] :
        new DirectoryInfo(root).EnumerateFiles(pattern, new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = 8, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint,
        });
}
