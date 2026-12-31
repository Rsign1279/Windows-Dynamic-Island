namespace Island.Core.Agents;

/// <summary>
/// Folds events into sessions. Hooks run as separate processes, so events can arrive late, twice or out of order.
/// Not thread-safe; <see cref="AgentService"/> locks.
/// </summary>
internal sealed class AgentRegistry(TimeProvider time)
{
    public const int MaxSessions = 40;
    /// <summary>Without a process to watch, an active agent that has been silent for this long is taken to be gone.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan KeepDisconnected = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan KeepInactive = TimeSpan.FromHours(4);
    private static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(1);

    private sealed class Entry
    {
        public required AgentSession Session;
        public required DateTimeOffset LastEvent;
        /// <summary>The state to return to when the last open prompt is answered.</summary>
        public AgentState Resume;
        public bool IsWatched;
    }

    private readonly Dictionary<(AgentProvider, string), Entry> _sessions = [];
    private readonly Dictionary<(AgentProvider, string), DateTimeOffset> _ended = [];

    /// <summary>Most recently updated first.</summary>
    public AgentSession[] Snapshot() => [.. _sessions.Values.Select(e => e.Session).OrderByDescending(s => s.LastUpdate)];

    public AgentSession? Find(AgentProvider provider, string sessionId) => _sessions.GetValueOrDefault((provider, sessionId))?.Session;

    public static bool IsActive(AgentState state) => state is AgentState.Initializing or AgentState.Thinking or AgentState.Executing
        or AgentState.RunningTools or AgentState.EditingFiles or AgentState.RunningTests or AgentState.WaitingForInput or AgentState.ApprovalRequired;

    /// <summary>Returns the session if its state changed.</summary>
    /// <param name="promptOpen">The session still waits for an approval, whatever else it is doing in parallel.</param>
    public AgentSession? Apply(AgentEvent e, bool promptOpen)
    {
        var key = (e.Provider, e.SessionId);
        var now = time.GetUtcNow();
        // The time comes from another process; do not let a wrong clock freeze or reorder a session.
        var at = e.Timestamp > now ? now : e.Timestamp < now - MaxDelay ? now - MaxDelay : e.Timestamp;
        FollowClock(now);
        if (_ended.TryGetValue(key, out var end) && at <= end) return null;
        if (e.SessionEnded)
        {
            _sessions.Remove(key);
            if (_ended.Count >= MaxSessions) _ended.Remove(_ended.MinBy(p => p.Value).Key);
            _ended[key] = at;
            return null;
        }

        var known = _sessions.TryGetValue(key, out var entry);
        if (!known)
        {
            if (_sessions.Count >= MaxSessions) Evict();
            _sessions[key] = entry = new()
            {
                LastEvent = at,
                Session = new() { Provider = e.Provider, SessionId = e.SessionId, State = AgentState.Unknown, StartedAt = at, LastUpdate = at },
            };
        }
        var old = entry!.Session;
        // A request for approval counts even when a later event has overtaken it: the user must see it.
        if (at < entry.LastEvent && e.State != AgentState.ApprovalRequired) return null;
        entry.LastEvent = at > entry.LastEvent ? at : entry.LastEvent;

        var state = e.State != AgentState.Unknown ? e.State
            : old.State == AgentState.ApprovalRequired && !promptOpen ? entry.Resume
            : old.State;
        if (state == AgentState.ApprovalRequired)
        {
            if (old.State != AgentState.ApprovalRequired) entry.Resume = old.State;
        }
        else if (promptOpen)
        {
            entry.Resume = state;
            state = AgentState.ApprovalRequired;
        }

        var informative = e.State != AgentState.Unknown && (state == e.State);
        entry.Session = old with
        {
            State = state,
            // A new task restarts the clock that the UI shows.
            StartedAt = e.Task is null ? old.StartedAt : at,
            LastUpdate = entry.LastEvent,
            WorkingDirectory = old.WorkingDirectory ?? e.WorkingDirectory,
            Task = e.Task ?? old.Task,
            Activity = informative ? e.Activity : old.Activity,
            ToolName = informative ? e.ToolName : old.ToolName,
            Error = informative ? e.Error : old.Error,
            InputTokens = e.InputTokens ?? old.InputTokens,
            OutputTokens = e.OutputTokens ?? old.OutputTokens,
            CostUsd = e.CostUsd ?? old.CostUsd,
            HostProcessId = e.HostProcessId ?? old.HostProcessId,
        };
        return !known || old.State != state ? entry.Session : null;
    }

    /// <summary>All prompts of the session have been answered.</summary>
    public AgentSession? ClearApproval(AgentProvider provider, string sessionId, AgentState? next = null)
    {
        if (!_sessions.TryGetValue((provider, sessionId), out var entry) || entry.Session.State != AgentState.ApprovalRequired) return null;
        return entry.Session = entry.Session with { State = next ?? entry.Resume, Activity = null };
    }

    /// <summary>Adds figures to a session that is already known.</summary>
    public bool Enrich(AgentProvider provider, string sessionId, long? inputTokens, long? outputTokens, decimal? costUsd)
    {
        if (!_sessions.TryGetValue((provider, sessionId), out var entry)) return false;
        var updated = entry.Session with
        {
            InputTokens = inputTokens ?? entry.Session.InputTokens,
            OutputTokens = outputTokens ?? entry.Session.OutputTokens,
            CostUsd = costUsd ?? entry.Session.CostUsd,
        };
        if (updated == entry.Session) return false;
        entry.Session = updated;
        return true;
    }

    public void SetWatched(AgentProvider provider, string sessionId, bool watched)
    {
        if (_sessions.TryGetValue((provider, sessionId), out var entry)) entry.IsWatched = watched;
    }

    /// <summary>The agent process is gone. Returns the session if it was in the middle of something.</summary>
    public AgentSession? ProcessExited(AgentProvider provider, string sessionId)
    {
        if (!_sessions.TryGetValue((provider, sessionId), out var entry)) return null;
        entry.IsWatched = false;
        if (IsActive(entry.Session.State)) return Disconnect(entry);
        _sessions.Remove((provider, sessionId));
        return null;
    }

    /// <summary>Drops what is out of date. Returns the sessions that turned out to be disconnected.</summary>
    public List<AgentSession> Expire()
    {
        var now = time.GetUtcNow();
        List<AgentSession> disconnected = [];
        foreach (var (key, entry) in _sessions.ToArray())
        {
            if (Deadline(entry) > now) continue;
            if (IsActive(entry.Session.State)) disconnected.Add(Disconnect(entry));
            else _sessions.Remove(key);
        }
        return disconnected;
    }

    /// <summary>When <see cref="Expire"/> next has something to do.</summary>
    public DateTimeOffset? NextDeadline()
    {
        FollowClock(time.GetUtcNow());
        var next = _sessions.Values.Select(Deadline).DefaultIfEmpty(DateTimeOffset.MaxValue).Min();
        return next == DateTimeOffset.MaxValue ? null : next;
    }

    /// <summary>
    /// After the clock was set back, everything known lies in the future: new events would look late and nothing would
    /// expire until the clock has caught up.
    /// </summary>
    private void FollowClock(DateTimeOffset now)
    {
        foreach (var entry in _sessions.Values.Where(e => e.Session.LastUpdate - now > MaxDelay || e.LastEvent - now > MaxDelay))
        {
            entry.LastEvent = now - MaxDelay;
            entry.Session = entry.Session with { LastUpdate = now, StartedAt = entry.Session.StartedAt > now ? now : entry.Session.StartedAt };
        }
        foreach (var key in _ended.Where(e => e.Value - now > MaxDelay).Select(e => e.Key).ToArray()) _ended.Remove(key);
    }

    private static DateTimeOffset Deadline(Entry e) =>
        e.Session.State == AgentState.Disconnected ? e.Session.LastUpdate + KeepDisconnected
        : e.IsWatched ? DateTimeOffset.MaxValue
        : e.Session.LastUpdate + (IsActive(e.Session.State) ? Silence : KeepInactive);

    private AgentSession Disconnect(Entry entry) =>
        entry.Session = entry.Session with
        {
            // Windows may give the process id to another program from now on.
            State = AgentState.Disconnected, Activity = null, ToolName = null, HostProcessId = null, LastUpdate = time.GetUtcNow(),
        };

    private void Evict() =>
        _sessions.Remove(_sessions.OrderBy(p => IsActive(p.Value.Session.State)).ThenBy(p => p.Value.Session.LastUpdate).First().Key);
}
