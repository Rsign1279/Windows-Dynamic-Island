using Island.Core.Agents;
using Island.Core.Media;
using Island.Core.Settings;
using Island.Core.Usage;

namespace Island.Core.Activities;

/// <summary>Turns service events into scheduler activities. The only place that decides what is worth attention.</summary>
public sealed class ActivityBridge : IDisposable
{
    public static readonly TimeSpan PausedMediaLinger = TimeSpan.FromMinutes(3);
    private const string MediaId = "media", AgentsId = "agents", CompletedId = "agents:completed";

    private readonly ActivityScheduler _scheduler;
    private readonly IMediaService _media;
    private readonly IAgentService _agents;
    private readonly IUsageService _usage;
    private readonly ISettingsService _settings;
    private readonly ITimer _pauseTimer;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _approvals = [];
    private readonly List<(string Session, DateTimeOffset At)> _completed = [];
    private PlaybackState _lastState;

    public ActivityBridge(ActivityScheduler scheduler, IMediaService media, IAgentService agents, IUsageService usage, ISettingsService settings, TimeProvider? time = null)
    {
        (_scheduler, _media, _agents, _usage, _settings, _time) = (scheduler, media, agents, usage, settings, time ?? TimeProvider.System);
        _pauseTimer = _time.CreateTimer(_ => OnPausedLong(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _media.Changed += OnMedia;
        _agents.Changed += OnAgents;
        _agents.SessionTransitioned += OnTransition;
        _usage.ThresholdCrossed += OnThreshold;
        _settings.Changed += OnSettings;
        OnSettings(_settings.Current, _settings.Current);
        OnMedia();
        OnAgents();
    }

    private void OnSettings(IslandSettings _, IslandSettings now) => _scheduler.Configure(now.Quiet, now.Fullscreen);

    private void OnMedia()
    {
        lock (_gate)
        {
            var m = _media.Current;
            var state = m?.State ?? PlaybackState.None;
            if (m is null || state is PlaybackState.None or PlaybackState.Stopped)
            {
                _pauseTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _scheduler.Withdraw(MediaId);
            }
            else if (state == PlaybackState.Paused)
            {
                // Only music that was heard lingers; a session that was already paused at startup does not claim the island.
                if (_lastState is PlaybackState.Playing or PlaybackState.Changing) _pauseTimer.Change(PausedMediaLinger, Timeout.InfiniteTimeSpan);
            }
            else
            {
                _pauseTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                // The view reads details from the service, so a new position or track does not re-post.
                _scheduler.Post(new(MediaId, ActivityKind.Media, ActivityPriority.Ambient, IslandSize.Compact, "Now playing"));
            }
            _lastState = state;
        }
    }

    private void OnPausedLong()
    {
        // Playback may have resumed just as the timer fired.
        lock (_gate) if (_lastState == PlaybackState.Paused) _scheduler.Withdraw(MediaId);
    }

    public static bool IsWorking(AgentState s) => s is AgentState.Initializing or AgentState.Thinking or AgentState.Executing
        or AgentState.RunningTools or AgentState.EditingFiles or AgentState.RunningTests or AgentState.WaitingForInput
        or AgentState.ApprovalRequired or AgentState.Blocked;

    private void OnAgents()
    {
        lock (_gate)
        {
            var working = _agents.Sessions.Count(s => IsWorking(s.State));
            if (working == 0) _scheduler.Withdraw(AgentsId);
            else _scheduler.Post(new(AgentsId, ActivityKind.Agents, ActivityPriority.Ambient, IslandSize.Compact, working == 1 ? "1 agent" : $"{working} agents"));

            var pending = _agents.PendingApprovals;
            foreach (var gone in _approvals.Where(id => pending.All(p => p.Id != id)).ToList())
            {
                _approvals.Remove(gone);
                _scheduler.Withdraw(ApprovalId(gone));
            }
            foreach (var p in pending.Where(p => _approvals.Add(p.Id)))
                _scheduler.Post(new(ApprovalId(p.Id), ActivityKind.Approval, ActivityPriority.Approval, IslandSize.Peek, "Agent requires attention", p.Summary, Payload: p));
        }
    }

    private static string ApprovalId(string id) => $"approval:{id}";

    private void OnTransition(AgentSession s)
    {
        var settings = _settings.Current;
        void Notify(string key, ActivityPriority priority, string title, string? detail, int seconds) =>
            _scheduler.Post(new(key, ActivityKind.Notification, priority, IslandSize.Peek, title, detail, TimeSpan.FromSeconds(seconds), s));
        lock (_gate)
        {
            // Older news about this session is wrong now, whether or not there is something new to say.
            var latest = s.State switch { AgentState.Failed => "failed", AgentState.Blocked => "blocked", AgentState.WaitingForInput => "question", _ => null };
            foreach (var k in (string[])["failed", "blocked", "question"]) if (k != latest) _scheduler.Withdraw($"{k}:{s.SessionId}");
            switch (s.State)
            {
                case AgentState.Completed when settings.NotifyCompletion:
                    // Several agents finishing together become one message instead of a queue of them.
                    var now = _time.GetUtcNow();
                    _completed.RemoveAll(c => now - c.At > TimeSpan.FromSeconds(5) || c.Session == s.SessionId);
                    _completed.Add((s.SessionId, now));
                    var n = _completed.Count;
                    Notify(CompletedId, ActivityPriority.Completion, n == 1 ? "Task finished" : $"{n} tasks finished", n == 1 ? s.ProjectName : null, 5);
                    break;
                case AgentState.Failed when settings.NotifyFailure:
                    Notify($"failed:{s.SessionId}", ActivityPriority.Failure, "Agent failed", s.ProjectName, 8);
                    break;
                case AgentState.Blocked when settings.NotifyFailure:
                    Notify($"blocked:{s.SessionId}", ActivityPriority.Failure, "Agent is blocked", s.ProjectName, 8);
                    break;
                case AgentState.WaitingForInput:
                    Notify($"question:{s.SessionId}", ActivityPriority.Question, "Agent is waiting for you", s.ProjectName, 8);
                    break;
            }
        }
    }

    private void OnThreshold(UsageSnapshot snapshot, UsageMetric metric, int threshold)
    {
        if (_settings.Current.NotifyUsage) _scheduler.Post(UsageFormat.Warning(snapshot, metric, _time.GetUtcNow()));
    }

    public void Dispose()
    {
        _media.Changed -= OnMedia;
        _agents.Changed -= OnAgents;
        _agents.SessionTransitioned -= OnTransition;
        _usage.ThresholdCrossed -= OnThreshold;
        _settings.Changed -= OnSettings;
        _pauseTimer.Dispose();
    }
}
