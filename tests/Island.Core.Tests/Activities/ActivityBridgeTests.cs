using Island.Core.Activities;
using Island.Core.Agents;
using Island.Core.Media;
using Island.Core.Settings;
using Island.Core.Usage;

namespace Island.Core.Tests.Activities;

public class ActivityBridgeTests
{
    private sealed class Media : IMediaService
    {
        public MediaSnapshot? Current { get; private set; }
        public IReadOnlyList<MediaSessionInfo> Sessions => [];
        public string? PinnedSessionId { get; set; }
        public event Action? Changed;
        public void Set(PlaybackState? s) { Current = s is null ? null : new("s", "App", "k", "T", "A", null, s.Value, 0, null, null, default, 1, null); Changed?.Invoke(); }
        public Task<bool> PlayPauseAsync() => throw new NotSupportedException();
        public Task<bool> NextAsync() => throw new NotSupportedException();
        public Task<bool> PreviousAsync() => throw new NotSupportedException();
        public Task<bool> SeekAsync(TimeSpan p) => throw new NotSupportedException();
        public double? GetVolume() => null;
        public bool SetVolume(double v) => false;
    }
    private sealed class Agents : IAgentService
    {
        public List<AgentSession> S = []; public List<ApprovalRequest> P = [];
        public IReadOnlyList<AgentSession> Sessions => S;
        public IReadOnlyList<ApprovalRequest> PendingApprovals => P;
        public event Action? Changed; public event Action<AgentSession>? SessionTransitioned;
        public event Action<ApprovalRequest>? ApprovalRequested { add { } remove { } }
        public bool Resolve(string id, ApprovalDecision d) => false;
        public void Raise() => Changed?.Invoke();
        public void Move(string id, AgentState st) { S.RemoveAll(x => x.SessionId == id); var s = new AgentSession { Provider = AgentProvider.ClaudeCode, SessionId = id, State = st, StartedAt = default, LastUpdate = default, WorkingDirectory = @"C:\src\demo" }; S.Add(s); Changed?.Invoke(); SessionTransitioned?.Invoke(s); }
    }
    private sealed class Usage : IUsageService
    {
        public IReadOnlyList<UsageSnapshot> Snapshots => [];
        public event Action? Changed { add { } remove { } }
        public event Action<UsageSnapshot, UsageMetric, int>? ThresholdCrossed;
        public Task RefreshAsync(CancellationToken ct) => Task.CompletedTask;
        public void Cross(double p) => ThresholdCrossed?.Invoke(new("claude", "Claude Code", ProviderStatus.Ok, [], null, ""), new("5h", "5-hour window", MetricKind.SubscriptionWindow, MetricConfidence.Verified, p), 90);
    }
    private sealed class Settings : ISettingsService
    {
        public IslandSettings Current { get; private set; } = new();
        public event Action<IslandSettings, IslandSettings>? Changed;
        public void Update(Func<IslandSettings, IslandSettings> c) { var o = Current; Current = c(o); Changed?.Invoke(o, Current); }
    }

    private readonly ManualTime _time = new(); private readonly Media _media = new(); private readonly Agents _agents = new();
    private readonly Usage _usage = new(); private readonly Settings _settings = new(); private readonly ActivityScheduler _s;
    public ActivityBridgeTests() { _s = new(_time); _ = new ActivityBridge(_s, _media, _agents, _usage, _settings, _time); }
    private Activity? Primary => _s.Current.Primary;
    private static ApprovalRequest Ask(string id) => new(id, AgentProvider.ClaudeCode, "s", "Bash", "Run a command", null, null, default, default, true, true);

    [Fact]
    public void Paused_music_lingers_then_leaves()
    {
        _media.Set(PlaybackState.Playing); _media.Set(PlaybackState.Paused);
        Assert.Equal(ActivityKind.Media, Primary!.Kind);
        _time.Advance(ActivityBridge.PausedMediaLinger + TimeSpan.FromSeconds(1));
        Assert.Null(Primary);
        _media.Set(PlaybackState.Playing); Assert.NotNull(Primary);
        _media.Set(null); Assert.Null(Primary);
    }

    [Fact] public void Session_that_starts_paused_does_not_appear() { _media.Set(PlaybackState.Paused); Assert.Null(Primary); }

    [Fact]
    public void Approvals_follow_the_service()
    {
        _agents.P.Add(Ask("1")); _agents.P.Add(Ask("2")); _agents.Raise();
        Assert.Equal("approval:1", Primary!.Id);
        _agents.P.RemoveAt(0); _agents.Raise(); Assert.Equal("approval:2", Primary!.Id);
        _agents.P.Clear(); _agents.Raise(); Assert.Null(Primary);
    }

    [Fact]
    public void Simultaneous_completions_are_one_message()
    {
        for (var i = 0; i < 4; i++) _agents.Move($"s{i}", AgentState.Completed);
        Assert.Equal("4 tasks finished", Primary!.Title);
        _time.Advance(TimeSpan.FromSeconds(5.1)); Assert.Null(Primary);
    }

    [Fact]
    public void Outdated_question_is_withdrawn_when_the_agent_moves_on()
    {
        _agents.Move("a", AgentState.WaitingForInput); Assert.Equal("Agent is waiting for you", Primary!.Title);
        _agents.Move("a", AgentState.Thinking); Assert.Equal(ActivityKind.Agents, Primary!.Kind);
    }

    [Fact]
    public void Usage_warning_never_rounds_up_and_respects_the_setting()
    {
        _usage.Cross(99.9); Assert.Equal("Claude Code at 99%", Primary!.Title);
        _time.Advance(TimeSpan.FromSeconds(9)); _settings.Update(s => s with { NotifyUsage = false });
        _usage.Cross(95); Assert.Null(Primary);
    }

    [Theory]
    [InlineData(AgentState.WaitingForInput, AgentState.Completed), InlineData(AgentState.WaitingForInput, AgentState.Failed)]
    [InlineData(AgentState.Blocked, AgentState.WaitingForInput), InlineData(AgentState.Failed, AgentState.Completed)]
    public void Only_the_latest_news_about_an_agent_is_shown(AgentState older, AgentState newer)
    {
        _agents.Move("a", older);
        var first = Primary!.Title;
        _agents.Move("a", newer);
        for (var i = 0; i < 40; i++)
        {
            Assert.NotEqual(first, Primary?.Title);
            _time.Advance(TimeSpan.FromSeconds(0.5));
        }
    }

    /// <summary>Services raise events on any thread, at the same time.</summary>
    [Fact]
    public async Task Media_agents_and_approvals_at_once_leave_nothing_behind()
    {
        PlaybackState?[] states = [PlaybackState.Playing, PlaybackState.Paused, PlaybackState.Changing, null];
        await Task.WhenAll(
            Task.Run(() => { for (var i = 0; i < 2000; i++) _media.Set(states[i % 4]); _media.Set(null); }),
            Task.Run(() =>
            {
                for (var i = 0; i < 2000; i++)
                {
                    if (i % 3 == 0) _agents.P = [Ask($"{i}"), Ask($"{i + 1}")]; else _agents.P = [];
                    _agents.Move($"s{i % 30}", (AgentState)(i % Enum.GetValues<AgentState>().Length));
                }
                _agents.P = []; _agents.S.Clear(); _agents.Raise();
            }),
            Task.Run(() => { for (var i = 0; i < 2000; i++) { _s.SetHover(i % 2 == 0); _s.OpenUser(ActivityKind.Media); _s.CloseUser(); } _s.SetHover(false); }));
        for (var i = 0; i < 60; i++) _time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(IslandPresentation.Dormant, _s.Current);
    }
}
