using System.Buffers.Text;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Island.Core.Agents;
using Island.Core.Ipc;
using Island.Core.Platform;
using Island.Core.Settings;
using Island.Tests;

namespace Island.Core.Tests.Agents;

/// <summary>Real hook process, real pipe, real service.</summary>
public sealed class HookEndToEndTests : IAsyncLifetime
{
    private const string Allow = """{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow"}}}""";

    private readonly FakeSettings _settings = new();
    private readonly AgentService _service;
    private readonly TestPipe _pipe;

    public HookEndToEndTests()
    {
        _service = new(_settings, NullLog.Instance);
        _pipe = new(_service.HandleAsync);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _service.Dispose();
        await _pipe.DisposeAsync();
    }

    private static string Payload(string name, string tool = """{"command":"dotnet test","description":"Run tests"}""", string extra = "") =>
        $$"""{"session_id":"s1","transcript_path":"/secret/t.jsonl","cwd":"/src/app","hook_event_name":"{{name}}","tool_name":"Bash","tool_input":{{tool}}{{extra}}}""";

    private async Task<ApprovalRequest> NextRequest(Task<HookProcess.Result> hook)
    {
        for (var i = 0; i < 1500 && _service.PendingApprovals.Count == 0 && !hook.IsCompleted; i++) await Task.Delay(20);
        // A hook that has ended says why; one that has not is still starting or waiting.
        Assert.True(_service.PendingApprovals.Count == 1, $"no request; hook: {(hook.IsCompleted ? await hook : "still running")}; server: {string.Join(" | ", _pipe.Log)}");
        return _service.PendingApprovals[0];
    }

    private static void AssertSilent(HookProcess.Result r) => Assert.Equal((0, "", ""), (r.ExitCode, r.Output, r.Error));

    [Theory]
    [InlineData("claude", ApprovalDecision.Allow, Allow)]
    [InlineData("codex", ApprovalDecision.Allow, Allow)]
    [InlineData("claude", ApprovalDecision.Defer, "")]
    public async Task Prints_the_documented_answer(string provider, ApprovalDecision decision, string expected)
    {
        var hook = HookProcess.RunAsync(_pipe.Name, Payload("PermissionRequest"), provider);
        var request = await NextRequest(hook);
        Assert.Equal(("dotnet test", "/src/app"), (request.Summary, request.WorkingDirectory));
        Assert.True(_service.Resolve(request.Id, decision));
        var result = await hook;
        Assert.Equal((0, expected, ""), (result.ExitCode, result.Output, result.Error));
    }

    [Fact]
    public async Task Prints_a_denial_with_a_reason()
    {
        var hook = HookProcess.RunAsync(_pipe.Name, Payload("PermissionRequest"), "claude");
        _service.Resolve((await NextRequest(hook)).Id, ApprovalDecision.Deny);
        using var json = JsonDocument.Parse((await hook).Output);
        var decision = json.RootElement.GetProperty("hookSpecificOutput").GetProperty("decision");
        Assert.Equal("deny", decision.GetProperty("behavior").GetString());
        Assert.False(string.IsNullOrEmpty(decision.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task Reports_events_and_the_agent_process()
    {
        AssertSilent(await HookProcess.RunAsync(_pipe.Name, Payload("PreToolUse"), "claude"));
        for (var i = 0; i < 100 && _service.Sessions.Count == 0; i++) await Task.Delay(20);
        var session = Assert.Single(_service.Sessions);
        Assert.Equal((AgentState.RunningTests, "Run tests", Environment.ProcessId), (session.State, session.Activity, session.HostProcessId));
    }

    [Theory]
    [InlineData("claude")]
    [InlineData("codex")]
    [InlineData("gemini")]
    public async Task Without_island_the_agent_notices_nothing(string provider) =>
        AssertSilent(await HookProcess.RunAsync("nobody-" + Guid.NewGuid().ToString("N")[..8], Payload("PermissionRequest"), provider));

    [Theory]
    [InlineData("not json", "claude")]
    [InlineData("", "claude")]
    [InlineData("[]", "claude")]
    [InlineData("""{"hook_event_name":5}""", "claude")]
    [InlineData("""{"hook_event_name":"PermissionRequest","hook_event_name":"Stop"}""", "claude")]
    [InlineData("{}", "unknown-agent")]
    public async Task Bad_input_is_silent(string input, string provider) => AssertSilent(await HookProcess.RunAsync(_pipe.Name, input, provider));

    [Fact]
    public async Task No_arguments_is_silent() => AssertSilent(await HookProcess.RunAsync(_pipe.Name, "{}"));

    [Fact]
    public async Task A_server_that_hangs_up_or_talks_nonsense_never_allows()
    {
        foreach (var reply in new byte[]?[] { null, "yes"u8.ToArray(), """{"v":2,"verdict":"allow"}"""u8.ToArray() })
        {
            var name = "it-" + Guid.NewGuid().ToString("N")[..12];
            using var server = TestPipe.Create(name);
            var hook = HookProcess.RunAsync(name, Payload("PermissionRequest"), "claude");
            await server.WaitForConnectionAsync();
            Assert.NotNull(await HookProtocol.ReadFrameAsync(server, false, default));
            if (reply is not null) await HookProtocol.WriteFrameAsync(server, reply, default);
            else server.Disconnect();
            AssertSilent(await hook);
        }
    }

    [Fact]
    public async Task Island_closing_while_the_hook_waits_defers()
    {
        var hook = HookProcess.RunAsync(_pipe.Name, Payload("PermissionRequest"), "claude");
        await NextRequest(hook);
        _service.Dispose();
        AssertSilent(await hook);
    }

    [Fact]
    public async Task A_killed_hook_withdraws_its_request()
    {
        using var kill = new CancellationTokenSource();
        var hook = HookProcess.RunProgramAsync(HookProcess.Exe, _pipe.Name, Payload("PermissionRequest"), ["claude"], kill.Token);
        var request = await NextRequest(hook);
        await kill.CancelAsync();
        await hook;
        for (var i = 0; i < 100 && _service.PendingApprovals.Count > 0; i++) await Task.Delay(20);
        Assert.False(_service.Resolve(request.Id, ApprovalDecision.Allow));
    }

    [Fact]
    public async Task With_approvals_off_the_hook_returns_at_once()
    {
        _settings.Current = new() { AgentApprovalsEnabled = false };
        var result = await HookProcess.RunAsync(_pipe.Name, Payload("PermissionRequest"), "codex");
        AssertSilent(result);
        Assert.True(result.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Stays_until_an_event_has_arrived_but_not_forever()
    {
        var name = "it-" + Guid.NewGuid().ToString("N")[..12];
        await using var pipe = TestPipe.Create(name);
        var hook = HookProcess.RunAsync(name, Payload("Stop"), "claude");
        await pipe.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.NotNull(await HookProtocol.ReadFrameAsync(pipe, reply: false, CancellationToken.None));
        // The connection stays open, as if Island hung.
        var result = await hook;
        AssertSilent(result);
        Assert.InRange(result.Elapsed.TotalMilliseconds, 450, 20_000);
    }

    [Fact]
    public async Task Only_shown_fields_leave_the_hook_process()
    {
        List<HookMessage> seen = [];
        await using var pipe = new TestPipe((m, _) => { seen.Add(m); return Task.FromResult(HookVerdict.Defer); });
        var secret = "SECRET" + new string('x', 5000);
        await HookProcess.RunAsync(pipe.Name, Payload("PostToolUse", $$"""{"file_path":"a.txt","content":"{{secret}}","command":"{{new string('c', 5000)}}"}""",
            $$""","tool_response":"{{secret}}","last_assistant_message":"{{secret}}" """), "claude");
        for (var i = 0; i < 100 && seen.Count == 0; i++) await Task.Delay(20);
        var payload = Assert.Single(seen).Payload;
        Assert.DoesNotContain("SECRET", payload.GetRawText());
        Assert.False(payload.TryGetProperty("transcript_path", out _));
        Assert.Equal(1000, payload.GetProperty("tool_input").GetProperty("command").GetString()!.Length);
    }

    [Fact]
    public async Task A_request_too_large_to_relay_is_left_to_the_agent()
    {
        var hook = HookProcess.RunAsync(_pipe.Name, Payload("PermissionRequest", $$"""{"file_path":"big.txt","content":"{{new string('x', 2_000_000)}}"}"""), "claude");
        var request = await NextRequest(hook);
        Assert.Equal((false, null), (request.SupportsDirectDecision, request.FullDetail));
        AssertSilent(await hook);
    }

    [Fact]
    public async Task Status_line_shows_the_previous_command_and_forwards_the_limits()
    {
        if (OperatingSystem.IsWindows()) return; // Covered with the Windows shells in Island.Windows.Tests.
        var limits = new TaskCompletionSource<double>();
        _service.StatusLineReceived += p => limits.TrySetResult(p.GetProperty("rate_limits").GetProperty("five_hour").GetProperty("used_percentage").GetDouble());
        const string input = """{"session_id":"s1","cwd":"/src/app","model":{"display_name":"Opus"},"rate_limits":{"five_hour":{"used_percentage":23.4}}}""";
        var previous = Base64Url.EncodeToString(Encoding.UTF8.GetBytes("""{"type":"command","command":"printf 'mine: '; head -c 17; exit 3"}"""));
        var result = await HookProcess.RunAsync(_pipe.Name, input, "statusline", "--previous", previous);
        Assert.Equal((0, "mine: {\"session_id\":\"s1"[..23]), (result.ExitCode, result.Output));
        Assert.Equal(23.4, await limits.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("Opus · app · 5h 23%", (await HookProcess.RunAsync("nobody", input, "statusline")).Output);
    }
}
