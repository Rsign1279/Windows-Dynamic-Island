using Island.Core.Usage;

namespace Island.Core.Tests.Usage;

public sealed class CodexUsageProviderTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 15, 0, 0, TimeSpan.Zero);
    private readonly TempFolder _dir = new();
    private readonly CodexUsageProvider _provider;

    public CodexUsageProviderTests() => _provider = new(new FakeTime(Now), _dir.Path);
    public void Dispose() => _dir.Dispose();

    private static string Stamp(DateTimeOffset at) => at.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

    /// <summary>
    /// Same shape as the token_count case in openai/codex codex-rs/rollout/src/tests.rs
    /// (rollout_line_decoder_preserves_canonical_json_compatibility), commit cfbdbdc.
    /// </summary>
    private static string TokenCount(DateTimeOffset at, double primary, double secondary, string limitId = "null", string name = "null", string extra = "\"credits\":null,\"individual_limit\":null") =>
        $$$"""{"timestamp":"{{{Stamp(at)}}}","ordinal":7,"type":"event_msg","payload":{"type":"token_count","info":null,"rate_limits":{"limit_id":{{{limitId}}},"limit_name":{{{name}}},"primary":{"used_percent":{{{primary}}},"window_minutes":300,"resets_at":{{{Now.AddHours(2).ToUnixTimeSeconds()}}} },"secondary":{"used_percent":{{{secondary}}},"window_minutes":10080,"resets_at":{{{Now.AddDays(3).ToUnixTimeSeconds()}}} },{{{extra}}},"spend_control_reached":null,"plan_type":"plus","rate_limit_reached_type":null} } }""" + "\n";

    private const string NoLimits = """{"timestamp":"2026-12-30T14:59:00.000Z","type":"event_msg","payload":{"type":"token_count","info":null,"rate_limits":null}}""" + "\n";

    /// <summary>TokenUsageRecord in codex-rs/protocol/src/protocol.rs, tagged as in codex-rs/history/src/rollout_payload.rs.</summary>
    private static string Usage(string response, DateTimeOffset at, long input, long cached, long output) =>
        $$$"""{"timestamp":"{{{Stamp(at)}}}","type":"token_usage_record","payload":{"thread_id":"t","turn_id":"1","session_id":"s","root_turn_id":"1","response_id":"{{{response}}}","model":"m","usage":{"input_tokens":{{{input}}},"cached_input_tokens":{{{cached}}},"cache_write_input_tokens":0,"output_tokens":{{{output}}},"reasoning_output_tokens":1,"total_tokens":{{{input + output}}} } } }""" + "\n";

    private string Rollout(string id, string text, string day = "2026/12/30") =>
        _dir.File($"sessions/{day}/rollout-2026-12-30T10-00-00-{id}.jsonl", text);

    [Fact]
    public async Task Takes_the_last_reading_of_a_session()
    {
        Rollout("a", TokenCount(Now.AddMinutes(-30), 10, 5) + TokenCount(Now.AddMinutes(-10), 12.5, 6) + NoLimits
            + """{"timestamp":"2026-12-30T14:59:30.000Z","type":"response_item","payload":{"type":"message","role":"user","content":[{"type":"input_text","text":"the string \"token_count\""}]}}""" + "\n");
        var snapshot = await _provider.FetchAsync(default);
        Assert.Equal(["5-hour limit", "Weekly limit"], snapshot.Metrics.Select(m => m.Label));
        Assert.Equal([12.5, 6], snapshot.Metrics.Select(m => m.UsedPercent!.Value));
        Assert.Equal(Now.AddMinutes(-10), snapshot.AsOf);
        Assert.Null(snapshot.Message);
    }

    [Fact]
    public async Task The_newest_reading_wins_across_sessions_whatever_the_file_order()
    {
        var newer = Rollout("a", TokenCount(Now.AddMinutes(-5), 40, 8), "2026/12/01");
        var older = Rollout("b", TokenCount(Now.AddMinutes(-60), 20, 7));
        File.SetLastWriteTimeUtc(newer, DateTime.UtcNow.AddMinutes(-5));
        File.SetLastWriteTimeUtc(older, DateTime.UtcNow);
        Assert.Equal(40, (await _provider.FetchAsync(default)).Metrics[0].UsedPercent);
    }

    [Fact]
    public async Task Finds_the_reading_behind_a_large_tool_output()
    {
        Rollout("a", TokenCount(Now, 33, 9) + "{\"type\":\"response_item\",\"payload\":\"" + new string('x', 3_000_000) + "\"}\n");
        Assert.Equal(33, (await _provider.FetchAsync(default)).Metrics[0].UsedPercent);
    }

    [Fact]
    public async Task Model_specific_limits_do_not_replace_the_main_one()
    {
        Rollout("a", TokenCount(Now.AddMinutes(-9), 10, 5, "\"codex\"") + TokenCount(Now.AddMinutes(-1), 95, 90, "\"codex_other\"", "\"Spark\""));
        var metrics = (await _provider.FetchAsync(default)).Metrics;
        Assert.Equal(["5-hour limit", "Weekly limit", "Spark 5-hour limit", "Spark weekly limit"], metrics.Select(m => m.Label));
        Assert.Equal(10, metrics[0].UsedPercent);
    }

    [Fact]
    public async Task Reads_spend_limits_and_credits()
    {
        var extra = "\"credits\":{\"has_credits\":true,\"unlimited\":false,\"balance\":\"12.5\"},\"individual_limit\":"
            + $$$"""{"unit":"credit","limit":"25000","used":"8000","remaining_percent":68,"resets_at":{{{Now.AddDays(9).ToUnixTimeSeconds()}}} }""";
        Rollout("a", TokenCount(Now, 1, 1, extra: extra));
        var metrics = (await _provider.FetchAsync(default)).Metrics;
        Assert.Equal(32, metrics.Single(m => m.Id == "codex:spend").UsedPercent);
        Assert.Equal(12.5m, metrics.Single(m => m.Id == "codex:credits").Value);
    }

    [Fact]
    public async Task Counts_responses_once_and_keeps_cached_input_apart()
    {
        Rollout("a", Usage("r1", Now.AddHours(-1), 1000, 900, 50) + Usage("r2", Now.AddHours(-1), 10, 0, 5));
        Rollout("fork", Usage("r1", Now.AddHours(-1), 1000, 900, 50));
        var today = (await _provider.FetchAsync(default)).Metrics.Single(m => m.Id == "tokens_today");
        Assert.Equal(165, today.Value);
        Assert.Contains("900 read from cache", today.Note);
    }

    [Fact]
    public async Task Versions_without_usage_records_show_no_token_count_rather_than_zero()
    {
        Rollout("a", TokenCount(Now, 1, 1));
        Assert.DoesNotContain((await _provider.FetchAsync(default)).Metrics, m => m.Kind == MetricKind.Tokens);
    }

    [Fact]
    public async Task Hostile_content_is_skipped()
    {
        Rollout("a", TokenCount(Now.AddMinutes(-9), 10, 5) + "{\"type\":\"token_count\"\n\"token_count\"\n[\"token_count\"]\n"
            + TokenCount(Now.AddDays(300), 99, 99) + TokenCount(Now, -1, 1e30) + new string('[', 100_000) + "\"token_count\"\n");
        Assert.Equal(10, (await _provider.FetchAsync(default)).Metrics[0].UsedPercent);
    }

    [Fact]
    public async Task Tells_not_installed_from_no_limits_yet()
    {
        Assert.Equal(ProviderStatus.NotDetected, (await _provider.FetchAsync(default)).Status);
        Rollout("a", NoLimits);
        var snapshot = await _provider.FetchAsync(default);
        Assert.Equal(ProviderStatus.Ok, snapshot.Status);
        Assert.Empty(snapshot.Metrics);
        Assert.NotNull(snapshot.Message);
    }
}

public sealed class GeminiUsageProviderTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 15, 0, 0, TimeSpan.Zero);
    private readonly TempFolder _dir = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Sums_messages_once_and_shows_no_percentage()
    {
        // MessageRecord and TokensSummary in google-gemini/gemini-cli packages/core/src/services/chatRecordingTypes.ts,
        // commit d27a931. A message is appended again when its tokens or tool calls arrive.
        const string message = """{"id":"m1","timestamp":"2026-12-30T14:00:00.000Z","type":"gemini","content":"","model":"gemini-3-pro","tokens":{"input":1000,"output":20,"cached":800,"thoughts":5,"tool":7,"total":1032}}""";
        _dir.File("tmp/project/chats/session-2026-12-30T14-00-aaaa.jsonl",
            """{"sessionId":"aaaa","projectHash":"p","startTime":"2026-12-30T14:00:00.000Z","kind":"main"}""" + "\n"
            + """{"id":"m1","timestamp":"2026-12-30T14:00:00.000Z","type":"gemini","content":"","tokens":null}""" + "\n"
            + message + "\n" + message + "\n" + """{"$set":{"lastUpdated":"2026-12-30T14:00:01.000Z"}}""" + "\n");
        var snapshot = await new GeminiUsageProvider(new FakeTime(Now), _dir.Path).FetchAsync(default);
        Assert.Equal(200 + 7 + 25, snapshot.Metrics.Single(m => m.Id == "tokens_today").Value);
        Assert.All(snapshot.Metrics, m => Assert.Null(m.UsedPercent));
    }
}
