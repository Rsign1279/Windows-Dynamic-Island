using System.Text;
using Island.Core.Platform;
using Island.Core.Usage;

namespace Island.Core.Tests.Usage;

public sealed class ClaudeUsageProviderTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 30, 15, 0, 0, TimeSpan.Zero);
    private readonly TempFolder _dir = new();
    private readonly FakeTime _time = new(Start);
    private readonly ClaudeUsageProvider _provider;

    public ClaudeUsageProviderTests() => _provider = Create();
    public void Dispose() => _dir.Dispose();

    private ClaudeUsageProvider Create() =>
        new(Path.Combine(_dir.Path, "state"), NullLog.Instance, _time, Path.Combine(_dir.Path, "claude"));

    /// <summary>
    /// The documented payload, reduced to the fields around the ones used here.
    /// Schema: https://code.claude.com/docs/en/statusline ("Full JSON schema").
    /// </summary>
    private static byte[] StatusLine(string session, long apiMs, double fiveHour, DateTimeOffset fiveHourReset, double week = 41.2, DateTimeOffset? weekReset = null) =>
        Encoding.UTF8.GetBytes($$"""
        {"cwd":"/work","session_id":"{{session}}","transcript_path":"/path/to/transcript.jsonl",
         "model":{"id":"claude-opus-5-5","display_name":"Opus"},"version":"2.1.90",
         "cost":{"total_cost_usd":0.01234,"total_duration_ms":45000,"total_api_duration_ms":{{apiMs}} },
         "context_window":{"used_percentage":8,"remaining_percentage":92,"current_usage":null},
         "rate_limits":{"five_hour":{"used_percentage":{{fiveHour}},"resets_at":{{fiveHourReset.ToUnixTimeSeconds()}} },
                        "seven_day":{"used_percentage":{{week}},"resets_at":{{(weekReset ?? Start.AddDays(4)).ToUnixTimeSeconds()}} } } }
        """);

    /// <summary>
    /// An assistant line as written by Claude Code 2.1. The format is not documented; field names were checked against
    /// a real transcript of version 2.1.358, and the token fields are those of the Messages API "usage" object.
    /// </summary>
    private static string Line(string message, string request, DateTimeOffset at, long input, long output, long cacheWrite = 0, long cacheRead = 0) =>
        $$$"""{"parentUuid":null,"isSidechain":false,"type":"assistant","uuid":"{{{Guid.NewGuid()}}}","timestamp":"{{{at:yyyy-MM-ddTHH:mm:ss.fffZ}}}","requestId":"{{{request}}}","message":{"id":"{{{message}}}","type":"message","role":"assistant","model":"claude-opus-5-5","content":[],"usage":{"input_tokens":{{{input}}},"cache_creation_input_tokens":{{{cacheWrite}}},"cache_read_input_tokens":{{{cacheRead}}},"output_tokens":{{{output}}} } } }""" + "\n";

    private async Task<UsageMetric?> Metric(string id, ClaudeUsageProvider? provider = null) =>
        (await (provider ?? _provider).FetchAsync(default)).Metrics.FirstOrDefault(m => m.Id == id);

    [Fact]
    public async Task Reads_the_documented_limits()
    {
        Assert.True(_provider.IngestStatusLine(StatusLine("s", 2300, 23.5, Start.AddHours(2))));
        var snapshot = await _provider.FetchAsync(default);
        Assert.Equal(ProviderStatus.Ok, snapshot.Status);
        Assert.Equal(Start, snapshot.AsOf);
        var five = snapshot.Metrics.Single(m => m.Id == "five_hour");
        Assert.Equal((23.5, MetricKind.SubscriptionWindow, MetricConfidence.Verified, Start.AddHours(2)),
            (five.UsedPercent!.Value, five.Kind, five.Confidence, five.ResetsAt!.Value));
        Assert.Equal(41.2, snapshot.Metrics.Single(m => m.Id == "seven_day").UsedPercent);
    }

    [Fact]
    public async Task Gateway_spend_is_an_estimate_and_its_dollars_are_optional()
    {
        // "The gateway computes used_usd from token counts, so it's an estimate" (statusline docs, spend limit fields).
        var body = $$$"""{"session_id":"s","rate_limits":{"spend_limit":{"used_percentage":62.8,"resets_at":{{{Start.AddDays(2).ToUnixTimeSeconds()}}},"used_usd":314.12,"limit_usd":500,"period":"monthly"} } }""";
        Assert.True(_provider.IngestStatusLine(Encoding.UTF8.GetBytes(body)));
        var spend = (await Metric("spend_limit"))!;
        Assert.Equal((MetricConfidence.Estimated, MetricKind.ApiCost, 314.12m), (spend.Confidence, spend.Kind, spend.Value!.Value));
    }

    [Fact]
    public async Task An_idle_session_repeating_an_old_reading_changes_nothing()
    {
        _provider.IngestStatusLine(StatusLine("idle", 100, 20, Start.AddHours(2)));
        _time.Now += TimeSpan.FromMinutes(10);
        _provider.IngestStatusLine(StatusLine("busy", 100, 60, Start.AddHours(2)));
        _time.Now += TimeSpan.FromMinutes(10);
        Assert.False(_provider.IngestStatusLine(StatusLine("idle", 100, 20, Start.AddHours(2))));
        Assert.Equal(60, (await Metric("five_hour"))!.UsedPercent);
        Assert.Equal(Start.AddMinutes(10), (await _provider.FetchAsync(default)).AsOf);
    }

    [Fact]
    public async Task A_new_response_is_believed_even_when_usage_went_down()
    {
        _provider.IngestStatusLine(StatusLine("s", 100, 80, Start.AddHours(2)));
        Assert.True(_provider.IngestStatusLine(StatusLine("s", 200, 10, Start.AddHours(2))));
        Assert.Equal(10, (await Metric("five_hour"))!.UsedPercent);
    }

    [Fact]
    public void The_same_value_after_a_new_response_renews_the_time()
    {
        _provider.IngestStatusLine(StatusLine("s", 100, 20, Start.AddHours(2)));
        _time.Now += TimeSpan.FromMinutes(20);
        UsageSnapshot? pushed = null;
        _provider.Pushed += s => pushed = s;
        Assert.True(_provider.IngestStatusLine(StatusLine("s", 200, 20, Start.AddHours(2))));
        Assert.Equal(_time.Now, pushed!.AsOf);
    }

    [Fact]
    public async Task A_first_payload_that_is_behind_is_ignored_but_a_new_window_is_taken()
    {
        _provider.IngestStatusLine(StatusLine("a", 100, 50, Start.AddHours(2)));
        // The reset time may differ a little between responses.
        Assert.False(_provider.IngestStatusLine(StatusLine("b", 100, 30, Start.AddHours(2).AddSeconds(3), week: 40)));
        Assert.True(_provider.IngestStatusLine(StatusLine("c", 100, 1, Start.AddHours(5))));
        Assert.Equal(1, (await Metric("five_hour"))!.UsedPercent);
    }

    [Fact]
    public async Task The_last_reading_survives_a_restart()
    {
        _provider.IngestStatusLine(StatusLine("s", 100, 33, Start.AddHours(2)));
        _time.Now += TimeSpan.FromMinutes(30);
        var restarted = Create();
        Assert.Equal(33, (await Metric("five_hour", restarted))!.UsedPercent);
        Assert.Equal(Start, (await restarted.FetchAsync(default)).AsOf);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"rate_limits":null}""")]
    [InlineData("""{"rate_limits":{"five_hour":"23"}}""")]
    [InlineData("""{"rate_limits":{"five_hour":{"used_percentage":"23","resets_at":1999999999}}}""")]
    [InlineData("""{"rate_limits":{"five_hour":{"used_percentage":-5,"resets_at":1999999999}}}""")]
    [InlineData("""{"rate_limits":{"five_hour":{"used_percentage":1e300,"resets_at":1999999999}}}""")]
    [InlineData("""{"rate_limits":{"five_hour":{"used_percentage":50,"resets_at":1000}}}""")]
    [InlineData("""{"session_id":"api-key-user","cost":{"total_api_duration_ms":5}}""")]
    public async Task Rejects_payloads_without_a_usable_limit(string json)
    {
        Assert.False(_provider.IngestStatusLine(Encoding.UTF8.GetBytes(json)));
        Assert.Equal(ProviderStatus.NotDetected, (await _provider.FetchAsync(default)).Status);
    }

    [Fact]
    public async Task A_damaged_state_file_is_ignored()
    {
        _dir.File("state/usage-claude.json", """{"AsOf":"2026-12-30T00:00:00Z","Windows":null}""");
        Assert.Equal(ProviderStatus.NotDetected, (await Create().FetchAsync(default)).Status);
        _dir.File("state/usage-claude.json", "garbage");
        Assert.Equal(ProviderStatus.NotDetected, (await Create().FetchAsync(default)).Status);
    }

    [Fact]
    public async Task Counts_each_response_once()
    {
        // One line per content block repeats the usage, and the output count grows while streaming.
        var a = Line("msg_1", "req_1", Start.AddHours(-1), 10, 5, cacheWrite: 100, cacheRead: 9000)
              + Line("msg_1", "req_1", Start.AddHours(-1), 10, 50, cacheWrite: 100, cacheRead: 9000)
              + Line("msg_1", "req_1", Start.AddHours(-1), 10, 50, cacheWrite: 100, cacheRead: 9000);
        _dir.File("claude/projects/p/one.jsonl", a + Line("msg_2", "req_2", Start.AddHours(-6), 1, 2));
        // A resumed or branched session copies earlier lines; a subagent has a file of its own.
        _dir.File("claude/projects/p/copy.jsonl", a);
        _dir.File("claude/projects/p/one/subagents/agent-x.jsonl", Line("msg_3", "req_3", Start.AddMinutes(-5), 1000, 0));

        Assert.Equal(160 + 3 + 1000, (await Metric("tokens_today"))!.Value);
        var recent = (await Metric("tokens_5h"))!;
        Assert.Equal(160 + 1000, recent.Value);
        Assert.Contains("9.0K read from cache", recent.Note);
    }

    [Fact]
    public async Task Excludes_yesterday_and_the_future_from_today()
    {
        _dir.File("claude/projects/p/s.jsonl",
            Line("a", "a", Start.Date.AddMinutes(-1), 1000, 0) + Line("b", "b", new(Start.Date, TimeSpan.Zero), 7, 0) + Line("c", "c", Start.AddHours(3), 5000, 0));
        Assert.Equal(7, (await Metric("tokens_today"))!.Value);
    }

    [Fact]
    public async Task Reads_only_what_was_appended_and_survives_corrupt_and_partial_lines()
    {
        var path = _dir.File("claude/projects/p/s.jsonl",
            Line("a", "a", Start, 1, 0) + "{\"type\":\"assistant\",\"usage\":\n" + "\0\0\0\n"
            + Line("huge", "huge", Start, long.MaxValue, 0) + Line("negative", "negative", Start, -5, 0) + "{\"type\":\"assis");
        Assert.Equal(1, (await Metric("tokens_today"))!.Value);
        File.AppendAllText(path, "tant\"}\n" + Line("b", "b", Start, 2, 0));
        Assert.Equal(3, (await Metric("tokens_today"))!.Value);
        // Replaced by a shorter file: nothing is lost and nothing is counted twice.
        File.WriteAllText(path, Line("b", "b", Start, 2, 0));
        Assert.Equal(3, (await Metric("tokens_today"))!.Value);
    }

    [Fact]
    public async Task Without_a_status_line_it_shows_tokens_and_says_how_to_get_limits()
    {
        _dir.File("claude/projects/p/s.jsonl", Line("a", "a", Start, 1, 0));
        var snapshot = await _provider.FetchAsync(default);
        Assert.All(snapshot.Metrics, m => Assert.Null(m.UsedPercent));
        Assert.Contains("status line", snapshot.Message);
    }

    [Fact]
    public async Task A_state_file_with_an_empty_window_does_not_block_new_readings()
    {
        _dir.File("state/usage-claude.json", """{"AsOf":"2026-12-30T00:00:00Z","Windows":{"five_hour":null,"seven_day":null}}""");
        var provider = Create();
        Assert.True(provider.IngestStatusLine(StatusLine("s", 100, 23.5, Start.AddHours(2))));
        Assert.Equal(23.5, (await Metric("five_hour", provider))!.UsedPercent);
    }
}
