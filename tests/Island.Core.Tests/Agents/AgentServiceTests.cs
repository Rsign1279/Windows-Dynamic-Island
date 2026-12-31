using Island.Core.Agents;
using Island.Core.Ipc;
using Island.Core.Platform;
using Island.Core.Settings;
using static Island.Core.Tests.Agents.Payloads;

namespace Island.Core.Tests.Agents;

public sealed class AgentServiceTests : IDisposable
{
    private readonly ManualTime _time = new();
    private readonly FakeSettings _settings = new();
    private readonly FakeProcesses _processes = new();
    private readonly AgentService _service;
    private readonly List<AgentState> _transitions = [];

    public AgentServiceTests()
    {
        _service = new(_settings, NullLog.Instance, _time, _processes);
        _service.SessionTransitioned += s => _transitions.Add(s.State);
    }

    public void Dispose() => _service.Dispose();

    private Task<HookVerdict> Send(string name, string more = "", int? pid = null, string session = "s1", TimeSpan? age = null,
        CancellationToken ct = default, string provider = "claude")
    {
        _time.Advance(TimeSpan.FromMilliseconds(10));
        return _service.HandleAsync(Hook(name, more, _time.Now - (age ?? TimeSpan.Zero), session, pid, provider), ct);
    }

    private AgentSession Session => Assert.Single(_service.Sessions);
    private ApprovalRequest Pending => Assert.Single(_service.PendingApprovals);

    [Fact]
    public async Task Follows_a_turn()
    {
        await Send("SessionStart", "\"source\":\"startup\"");
        await Send("UserPromptSubmit", "\"prompt\":\"Fix the bug\"");
        var started = Session.StartedAt;
        await Send("PreToolUse", "\"tool_name\":\"Edit\",\"tool_input\":{\"file_path\":\"C:\\\\x\\\\Program.cs\"}");
        Assert.Equal(("Fix the bug", "Editing Program.cs", "Edit", "island-windows"),
            (Session.Task, Session.Activity, Session.ToolName, Session.ProjectName));
        await Send("PostToolUse", "\"tool_name\":\"Edit\"");
        await Send("Stop");
        Assert.Equal([AgentState.Idle, AgentState.Thinking, AgentState.EditingFiles, AgentState.Thinking, AgentState.Completed], _transitions);
        Assert.Equal(started, Session.StartedAt);
        Assert.Null(Session.ToolName);
        await Send("SessionEnd");
        Assert.Empty(_service.Sessions);
    }

    [Fact]
    public async Task Late_events_do_not_rewrite_history()
    {
        await Send("Stop");
        await Send("PreToolUse", BashInput, age: TimeSpan.FromSeconds(1));
        Assert.Equal(AgentState.Completed, Session.State);
        await Send("SessionEnd");
        await Send("PostToolUse", BashInput, age: TimeSpan.FromSeconds(1));
        Assert.Empty(_service.Sessions);
        // Resuming the same session later is not a late event.
        await Send("SessionStart");
        Assert.Equal(AgentState.Idle, Session.State);
    }

    [Theory]
    [InlineData(1), InlineData(400)]
    public async Task Setting_the_clock_back_does_not_freeze_a_session(int days)
    {
        await Send("UserPromptSubmit");
        _time.SetBack(TimeSpan.FromDays(days));
        await Send("PreToolUse", BashInput);
        Assert.Equal(AgentState.RunningTools, Session.State);
        await Send("Stop");
        Assert.Equal(AgentState.Completed, Session.State);
        Assert.Equal(_time.Now, Session.LastUpdate);
        _time.Advance(AgentRegistry.KeepInactive + TimeSpan.FromMinutes(1));
        Assert.Empty(_service.Sessions);
    }

    [Fact]
    public async Task A_session_can_be_resumed_after_the_clock_was_set_back()
    {
        await Send("SessionStart");
        await Send("SessionEnd");
        _time.SetBack(TimeSpan.FromHours(3));
        await Send("SessionStart");
        Assert.Equal(AgentState.Idle, Session.State);
    }

    [Fact]
    public async Task Requests_of_sessions_that_were_pushed_out_go_with_them()
    {
        _settings.Current = _settings.Current with { AgentApprovalsEnabled = false };
        for (var i = 0; i < AgentRegistry.MaxSessions + 20; i++) await Send("PermissionRequest", BashInput, session: $"s{i}");
        var known = _service.Sessions.Select(s => s.SessionId).ToHashSet();
        Assert.Equal(AgentRegistry.MaxSessions, known.Count);
        Assert.All(_service.PendingApprovals, p => Assert.Contains(p.SessionId, known));
    }

    [Fact]
    public async Task A_wrong_clock_does_not_freeze_a_session()
    {
        await Send("UserPromptSubmit", age: TimeSpan.FromDays(-400));
        await Send("Stop");
        Assert.Equal(AgentState.Completed, Session.State);
    }

    [Theory]
    [InlineData(ApprovalDecision.Allow, HookVerdict.Allow, AgentState.RunningTools)]
    [InlineData(ApprovalDecision.Deny, HookVerdict.Deny, AgentState.Thinking)]
    [InlineData(ApprovalDecision.Defer, HookVerdict.Defer, AgentState.ApprovalRequired)]
    public async Task Passes_on_the_decision(ApprovalDecision decision, HookVerdict verdict, AgentState after)
    {
        await Send("PreToolUse", BashInput);
        var answer = Send("PermissionRequest", BashInput);
        Assert.Equal(AgentState.ApprovalRequired, Session.State);
        Assert.True(Pending.SupportsDirectDecision);
        Assert.False(answer.IsCompleted);
        Assert.True(_service.Resolve(Pending.Id, decision));
        Assert.Equal(verdict, await answer);
        Assert.Equal(after, Session.State);
        Assert.Empty(_service.PendingApprovals);
    }

    [Fact]
    public async Task A_decision_counts_once_and_only_for_its_own_request()
    {
        var first = Send("PermissionRequest", BashInput);
        var second = Send("PermissionRequest", BashInput, session: "s2");
        var id = _service.PendingApprovals[0].Id;
        Assert.True(_service.Resolve(id, ApprovalDecision.Allow));
        Assert.False(_service.Resolve(id, ApprovalDecision.Allow));
        Assert.False(_service.Resolve("unknown", ApprovalDecision.Allow));
        Assert.Equal(HookVerdict.Allow, await first);
        Assert.False(second.IsCompleted);
        Assert.Equal("s2", Pending.SessionId);
    }

    [Theory]
    [InlineData("claude", 120)]
    [InlineData("codex", 30)]
    public async Task Time_running_out_defers_and_never_allows(string provider, int seconds)
    {
        var answer = Send("PermissionRequest", BashInput, provider: provider);
        var id = Pending.Id;
        _time.Advance(TimeSpan.FromSeconds(seconds - 1));
        Assert.False(answer.IsCompleted);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HookVerdict.Defer, await answer);
        Assert.False(_service.Resolve(id, ApprovalDecision.Allow));
        // The agent's own prompt is still open.
        Assert.Equal(AgentState.ApprovalRequired, Session.State);
    }

    [Fact]
    public async Task Disconnect_defers()
    {
        using var hook = new CancellationTokenSource();
        var answer = Send("PermissionRequest", BashInput, ct: hook.Token);
        hook.Cancel();
        Assert.Equal(HookVerdict.Defer, await answer);
        Assert.Empty(_service.PendingApprovals);
    }

    [Fact]
    public async Task Shutdown_defers_everything()
    {
        var answers = new[] { Send("PermissionRequest", BashInput), Send("PermissionRequest", BashInput, session: "s2") };
        _service.Dispose();
        Assert.All(await Task.WhenAll(answers), v => Assert.Equal(HookVerdict.Defer, v));
        Assert.Equal(HookVerdict.Defer, await Send("PermissionRequest", BashInput));
    }

    [Fact]
    public async Task A_flood_of_requests_is_bounded()
    {
        var answers = Enumerable.Range(0, 30).Select(i => Send("PermissionRequest", BashInput, session: $"s{i}")).ToArray();
        Assert.Equal(ApprovalBroker.MaxPending, _service.PendingApprovals.Count);
        Assert.All(answers[ApprovalBroker.MaxPending..], a => Assert.Equal(HookVerdict.Defer, a.Result));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Answering_in_the_terminal_withdraws_the_card()
    {
        await Send("PreToolUse", BashInput);
        var answer = Send("PermissionRequest", BashInput);
        await Send("PostToolUse", "\"tool_name\":\"Read\",\"tool_input\":{\"file_path\":\"other\"}");
        Assert.False(answer.IsCompleted);
        Assert.Equal(AgentState.ApprovalRequired, Session.State);
        await Send("PostToolUse", BashInput);
        Assert.Equal(HookVerdict.Defer, await answer);
        Assert.Equal(AgentState.Thinking, Session.State);
    }

    [Theory]
    [InlineData("Interrupt")]
    [InlineData("UserPromptSubmit")]
    [InlineData("Stop")]
    [InlineData("SessionEnd")]
    public async Task The_end_of_a_turn_withdraws_the_card(string name)
    {
        var answer = Send("PermissionRequest", "\"agent_id\":\"sub\"," + BashInput);
        await Send(name);
        Assert.Equal(HookVerdict.Defer, await answer);
        Assert.Empty(_service.PendingApprovals);
        Assert.DoesNotContain(_service.Sessions, s => s.State == AgentState.ApprovalRequired);
    }

    [Fact]
    public async Task A_subagents_request_returns_the_session_to_its_state()
    {
        await Send("PreToolUse", "\"tool_name\":\"Agent\",\"tool_input\":{\"description\":\"Search\"}");
        _ = Send("PermissionRequest", "\"agent_id\":\"sub\"," + BashInput);
        Assert.Equal(AgentState.ApprovalRequired, Session.State);
        await Send("PostToolUse", "\"agent_id\":\"sub\"," + BashInput);
        Assert.Equal(AgentState.RunningTools, Session.State);
    }

    [Theory]
    [InlineData(false, QuietMode.Off)]
    [InlineData(true, QuietMode.Silent)]
    public async Task With_approvals_off_the_agent_prompts_at_once(bool enabled, QuietMode quiet)
    {
        _settings.Current = new() { AgentApprovalsEnabled = enabled, Quiet = quiet };
        Assert.Equal(HookVerdict.Defer, await Send("PermissionRequest", BashInput));
        Assert.False(Pending.SupportsDirectDecision);
        Assert.False(_service.Resolve(Pending.Id, ApprovalDecision.Allow));
        Assert.True(_service.Resolve(Pending.Id, ApprovalDecision.Defer));
    }

    [Fact]
    public async Task An_event_can_never_ask_for_a_decision()
    {
        // The kind decides whether anybody waits for the answer; the payload must not claim otherwise.
        var message = Hook("PermissionRequest", BashInput, _time.Now) with { Kind = HookKind.Event };
        Assert.Equal(HookVerdict.Defer, await _service.HandleAsync(message, default));
        Assert.False(Pending.SupportsDirectDecision);
    }

    [Fact]
    public async Task A_listener_finds_the_request_it_is_told_about()
    {
        var found = false;
        _service.ApprovalRequested += r => found = _service.PendingApprovals.Contains(r);
        _ = Send("PermissionRequest", BashInput);
        Assert.True(found);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Process_exit_disconnects_a_busy_agent_and_removes_an_idle_one()
    {
        await Send("UserPromptSubmit", pid: 7);
        var answer = Send("PermissionRequest", BashInput, pid: 7);
        await Send("Stop", pid: 8, session: "s2");
        _processes.Exit(8);
        _processes.Exit(7);
        Assert.Equal(AgentState.Disconnected, Session.State);
        Assert.Equal(HookVerdict.Defer, await answer);
        _time.Advance(AgentRegistry.KeepDisconnected);
        Assert.Empty(_service.Sessions);
        Assert.Equal(0, _processes.Active);
    }

    [Fact]
    public async Task A_short_lived_wrapper_is_not_mistaken_for_the_agent_twice()
    {
        await Send("UserPromptSubmit", pid: 7);
        _processes.Exit(7);
        await Send("PreToolUse", BashInput, pid: 8);
        Assert.Equal(AgentState.RunningTools, Session.State);
        Assert.Equal(0, _processes.Active);
    }

    [Fact]
    public async Task Silence_only_matters_without_a_process()
    {
        _processes.Unwatchable.Add(9);
        await Send("UserPromptSubmit", pid: 7);
        await Send("UserPromptSubmit", pid: 9, session: "s2");
        _time.Advance(AgentRegistry.Silence);
        Assert.Equal(AgentState.Thinking, _service.Sessions.Single(s => s.SessionId == "s1").State);
        Assert.Equal(AgentState.Disconnected, _service.Sessions.Single(s => s.SessionId == "s2").State);
    }

    [Fact]
    public async Task Sessions_are_bounded_and_busy_ones_are_kept()
    {
        await Send("UserPromptSubmit", session: "busy");
        for (var i = 0; i < 100; i++) await Send("Stop", session: $"done{i}", pid: 1000 + i);
        Assert.Equal(AgentRegistry.MaxSessions, _service.Sessions.Count);
        Assert.Contains(_service.Sessions, s => s.SessionId == "busy");
        Assert.True(_processes.Active <= AgentRegistry.MaxSessions);
    }

    [Fact]
    public async Task Status_line_adds_cost_and_is_passed_on()
    {
        var status = Hook("x") with
        {
            Kind = HookKind.StatusLine,
            Payload = Json("""{"session_id":"s1","cost":{"total_cost_usd":0.0123},"context_window":{"total_input_tokens":15500,"total_output_tokens":null},"rate_limits":{}}"""),
        };
        var received = 0;
        _service.StatusLineReceived += p => received += p.TryGetProperty("rate_limits", out _) ? 1 : 0;
        await _service.HandleAsync(status, default);
        Assert.Empty(_service.Sessions);
        await Send("Stop");
        var updated = Session.LastUpdate;
        await _service.HandleAsync(status, default);
        Assert.Equal((15500L, (long?)null, 0.0123m, updated), (Session.InputTokens, Session.OutputTokens, Session.CostUsd, Session.LastUpdate));
        Assert.Equal(2, received);
    }

    [Fact]
    public async Task Listeners_hear_of_changes_in_order()
    {
        // While a listener is busy with one change, the next one happens on another thread.
        List<AgentState> heard = [];
        _service.SessionTransitioned += s =>
        {
            if (s.State == AgentState.Idle) Task.Run(() => Send("UserPromptSubmit")).Wait();
            heard.Add(s.State);
        };
        await Send("SessionStart");
        Assert.Equal([AgentState.Idle, AgentState.Thinking], heard);
    }

    [Fact]
    public async Task Concurrent_messages_are_safe()
    {
        await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(async () =>
        {
            var answer = _service.HandleAsync(Hook("PermissionRequest", BashInput, _time.Now, $"s{i % 10}"), default);
            foreach (var r in _service.PendingApprovals) _service.Resolve(r.Id, ApprovalDecision.Deny);
            Assert.NotEqual(HookVerdict.Allow, await answer);
        })));
        Assert.Empty(_service.PendingApprovals);
    }
}

public class ApprovalReviewTests
{
    private readonly ManualTime _time = new();

    private ApprovalRequest Request(string id, bool direct = true) => new(id, AgentProvider.ClaudeCode, "s", "Bash", "ls", "command\nls",
        null, _time.Now, _time.Now.AddSeconds(120), direct, false);

    [Fact]
    public void Allow_opens_only_after_everything_was_readable_for_a_moment()
    {
        var review = new ApprovalReview(_time);
        review.Update([Request("a")]);
        Assert.False(review.CanDeny);
        review.MarkRead(); // Before the review starts, this must not count.
        _time.Advance(ApprovalReview.Guard);
        review.BeginReview();
        Assert.True(review.CanDeny);
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.False(review.CanAllow);
        review.MarkRead();
        _time.Advance(ApprovalReview.Guard - TimeSpan.FromMilliseconds(1));
        review.MarkRead();
        Assert.False(review.CanAllow);
        _time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(review.CanAllow);
    }

    [Fact]
    public void A_new_request_never_replaces_the_one_under_review()
    {
        var review = new ApprovalReview(_time);
        ApprovalRequest a = Request("a"), b = Request("b");
        review.Update([a]);
        review.BeginReview();
        review.MarkRead();
        _time.Advance(ApprovalReview.Guard);
        review.Update([b, a]);
        Assert.Equal(("a", 2, true), (review.Current!.Id, review.PendingCount, review.CanAllow));
        review.Update([b]);
        Assert.Equal(("a", true, false), (review.Current!.Id, review.IsGone, review.CanAllow));
        Assert.False(review.CanDeny);
        review.EndReview([b]);
        Assert.Equal(("b", false), (review.Current!.Id, review.IsReviewing));
        review.BeginReview();
        Assert.False(review.CanAllow);
    }

    [Fact]
    public void Expired_or_indirect_requests_cannot_be_decided()
    {
        var review = new ApprovalReview(_time);
        review.Update([Request("a", direct: false)]);
        review.BeginReview();
        Assert.False(review.CanDeny);
        review.EndReview([Request("b")]);
        review.BeginReview();
        review.MarkRead();
        _time.Advance(TimeSpan.FromSeconds(120));
        Assert.False(review.CanAllow);
    }
}
