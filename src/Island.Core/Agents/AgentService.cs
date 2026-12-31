using System.Collections.Concurrent;
using System.Text.Json;
using Island.Core.Ipc;
using Island.Core.Platform;
using Island.Core.Settings;

namespace Island.Core.Agents;

/// <summary>
/// Tracks coding agents from the messages of their hooks. Pass <see cref="HandleAsync"/> to a <see cref="HookServer"/>.
/// Everything stays in memory; nothing about sessions or requests is written to disk or to the log.
/// </summary>
public sealed class AgentService : IAgentService, IDisposable
{
    /// <summary>How long to show a request that only the agent's own prompt can answer, if nothing else is heard.</summary>
    private static readonly TimeSpan NoticeTime = TimeSpan.FromMinutes(10);

    private sealed record OpenPrompt(string ApprovalId, AgentProvider Provider, string SessionId, string AgentKey, string? ToolKey);
    private sealed record Watched(int Pid, IDisposable Subscription);

    private readonly ISettingsService _settings;
    private readonly ILog _log;
    private readonly TimeProvider _time;
    private readonly IProcessWatcher _processes;
    private readonly AgentRegistry _registry;
    private readonly ApprovalBroker _approvals;
    private readonly ITimer _expiry;

    private readonly Lock _gate = new();
    /// <summary>
    /// Prompts that are open in an agent. They outlive the request shown in Island: when that expires, the agent's own
    /// prompt is still waiting.
    /// </summary>
    private readonly List<OpenPrompt> _prompts = [];
    private readonly Dictionary<(AgentProvider, string), Watched> _watched = [];
    /// <summary>Sessions whose reported process ended while the session went on, so that it says nothing about them.</summary>
    private readonly HashSet<(AgentProvider, string)> _unreliable = [];
    /// <summary>Filled under the lock. Hooks run at the same time, and listeners must still hear about changes in order.</summary>
    private readonly ConcurrentQueue<AgentSession> _transitions = new();
    private bool _raising;
    private bool _disposed;

    public AgentService(ISettingsService settings, ILog log) : this(settings, log, TimeProvider.System, new ProcessWatcher()) { }

    internal AgentService(ISettingsService settings, ILog log, TimeProvider time, IProcessWatcher processes)
    {
        (_settings, _log, _time, _processes) = (settings, log, time, processes);
        _registry = new(time);
        _approvals = new(time);
        _approvals.Changed += () => Changed?.Invoke();
        _expiry = time.CreateTimer(_ => Expire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public IReadOnlyList<AgentSession> Sessions { get { lock (_gate) return _registry.Snapshot(); } }
    public IReadOnlyList<ApprovalRequest> PendingApprovals => _approvals.Pending;

    public event Action? Changed;
    public event Action<AgentSession>? SessionTransitioned;
    public event Action<ApprovalRequest>? ApprovalRequested;

    /// <summary>The filtered status line JSON of a Claude Code session, which holds the account's rate limits.</summary>
    public event Action<JsonElement>? StatusLineReceived;

    public bool Resolve(string approvalId, ApprovalDecision decision) => _approvals.Resolve(approvalId, decision);

    public async Task<HookVerdict> HandleAsync(HookMessage message, CancellationToken ct)
    {
        if (message.Kind == HookKind.StatusLine)
        {
            HandleStatusLine(message.Payload);
            return HookVerdict.Defer;
        }
        if (HookAdapter.Parse(message) is not { } hook)
        {
            _log.Info("agents", "Ignored a hook event without a known provider or session");
            return HookVerdict.Defer;
        }

        var e = hook.Event;
        ApprovalRequest? request = null;
        List<string> answered;
        lock (_gate)
        {
            if (_disposed) return HookVerdict.Defer;
            answered = Settle(hook);
            if (hook.Prompt is { } prompt)
            {
                var canDecide = message.Kind == HookKind.Permission && prompt.CanDecide
                    && _settings.Current is { AgentApprovalsEnabled: true, Quiet: not QuietMode.Silent };
                var now = _time.GetUtcNow();
                request = new(Guid.NewGuid().ToString("N"), e.Provider, e.SessionId, prompt.ToolName, prompt.Summary, prompt.Detail,
                    e.WorkingDirectory, now, now + (canDecide ? HookProtocol.DecisionTime(message.Provider) : NoticeTime),
                    canDecide, prompt.IsSensitive);
                _prompts.Add(new(request.Id, e.Provider, e.SessionId, hook.AgentKey, hook.ToolKey));
            }
            Transitioned(_registry.Apply(e, HasPrompt(e.Provider, e.SessionId)));
            // The registry keeps a limited number of sessions; one that had to make room takes its prompts with it.
            var orphaned = _prompts.FindAll(p => p.ApprovalId != request?.Id && _registry.Find(p.Provider, p.SessionId) is null);
            _prompts.RemoveAll(orphaned.Contains);
            answered.AddRange(orphaned.Select(p => p.ApprovalId));
            Watch(e, message.AgentStarted);
            ScheduleExpiry();
        }
        foreach (var id in answered) _approvals.Withdraw(id);

        if (request is null)
        {
            Raise();
            return HookVerdict.Defer;
        }
        // Submit first, so that listeners find the request in PendingApprovals.
        var decided = _approvals.SubmitAsync(request, request.SupportsDirectDecision ? ct : CancellationToken.None);
        Raise();
        if (!decided.IsCompleted) ApprovalRequested?.Invoke(request);
        if (!request.SupportsDirectDecision) return HookVerdict.Defer;

        var decision = await decided.ConfigureAwait(false);
        if (decision == ApprovalDecision.Defer) return HookVerdict.Defer;
        lock (_gate)
        {
            _prompts.RemoveAll(p => p.ApprovalId == request.Id);
            if (!HasPrompt(e.Provider, e.SessionId))
                Transitioned(_registry.ClearApproval(e.Provider, e.SessionId, decision == ApprovalDecision.Deny ? AgentState.Thinking : null));
        }
        Raise();
        return decision == ApprovalDecision.Allow ? HookVerdict.Allow : HookVerdict.Deny;
    }

    private void HandleStatusLine(JsonElement payload)
    {
        var changed = false;
        if (HookAdapter.ParseStatusLine(payload) is { } s)
            lock (_gate) changed = _registry.Enrich(AgentProvider.ClaudeCode, s.SessionId, s.InputTokens, s.OutputTokens, s.CostUsd);
        StatusLineReceived?.Invoke(payload);
        if (changed) Changed?.Invoke();
    }

    private bool HasPrompt(AgentProvider provider, string sessionId) =>
        _prompts.Exists(p => p.Provider == provider && p.SessionId == sessionId);

    /// <summary>Removes the prompts that an event shows to have been answered in the agent. Returns their approval ids.</summary>
    private List<string> Settle(ParsedHook hook)
    {
        if (hook.Settles == Settles.Nothing) return [];
        var answered = _prompts.FindAll(p => p.Provider == hook.Event.Provider && p.SessionId == hook.Event.SessionId && (hook.Settles == Settles.Session
            || p.AgentKey == hook.AgentKey && (p.ToolKey is null || p.ToolKey == hook.ToolKey)));
        // A tool event answers one request, even if the same call was made twice.
        if (hook.Settles == Settles.SameTool && answered.Count > 1) answered.RemoveRange(1, answered.Count - 1);
        _prompts.RemoveAll(answered.Contains);
        return answered.ConvertAll(p => p.ApprovalId);
    }

    /// <summary>Learns of the end of the agent process, because a closed terminal does not run any hook.</summary>
    private void Watch(AgentEvent e, DateTimeOffset? started)
    {
        var key = (e.Provider, e.SessionId);
        foreach (var gone in _watched.Keys.Where(k => _registry.Find(k.Item1, k.Item2) is null).ToArray()) StopWatching(gone);
        _unreliable.RemoveWhere(k => _registry.Find(k.Item1, k.Item2) is null);

        if (e.HostProcessId is not { } pid || _registry.Find(e.Provider, e.SessionId) is null || _unreliable.Contains(key)) return;
        if (_watched.TryGetValue(key, out var current))
        {
            if (current.Pid == pid) return;
            StopWatching(key);
        }
        if (_processes.Watch(pid, started, () => ProcessExited(key, pid)) is { } subscription)
        {
            _watched[key] = new(pid, subscription);
            _registry.SetWatched(e.Provider, e.SessionId, true);
        }
    }

    private void StopWatching((AgentProvider, string) key)
    {
        if (_watched.Remove(key, out var watched)) watched.Subscription.Dispose();
        _registry.SetWatched(key.Item1, key.Item2, false);
    }

    private void ProcessExited((AgentProvider Provider, string Id) key, int pid)
    {
        List<string> withdrawn;
        lock (_gate)
        {
            if (_disposed || !_watched.TryGetValue(key, out var watched) || watched.Pid != pid) return;
            StopWatching(key);
            var disconnected = _registry.ProcessExited(key.Provider, key.Id);
            Transitioned(disconnected);
            // If the session is heard from again, this was not the agent's own process.
            if (disconnected is not null) _unreliable.Add(key);
            withdrawn = RemovePrompts(key);
            ScheduleExpiry();
        }
        foreach (var id in withdrawn) _approvals.Withdraw(id);
        Raise();
    }

    private void Expire()
    {
        List<string> withdrawn;
        lock (_gate)
        {
            if (_disposed) return;
            var disconnected = _registry.Expire();
            disconnected.ForEach(Transitioned);
            withdrawn = [.. disconnected.SelectMany(s => RemovePrompts((s.Provider, s.SessionId)))];
            ScheduleExpiry();
        }
        foreach (var id in withdrawn) _approvals.Withdraw(id);
        Raise();
    }

    private List<string> RemovePrompts((AgentProvider Provider, string Id) key)
    {
        var mine = _prompts.FindAll(p => p.Provider == key.Provider && p.SessionId == key.Id);
        _prompts.RemoveAll(mine.Contains);
        return mine.ConvertAll(p => p.ApprovalId);
    }

    private void ScheduleExpiry()
    {
        var due = _registry.NextDeadline() - _time.GetUtcNow();
        _expiry.Change(due is null ? Timeout.InfiniteTimeSpan : due < TimeSpan.Zero ? TimeSpan.Zero : due.Value, Timeout.InfiniteTimeSpan);
    }

    private void Transitioned(AgentSession? session)
    {
        if (session is not null) _transitions.Enqueue(session);
    }

    /// <summary>One thread at a time tells the listeners; it also takes over what others add meanwhile.</summary>
    private void Raise()
    {
        while (!_transitions.IsEmpty && !Interlocked.Exchange(ref _raising, true))
            try { while (_transitions.TryDequeue(out var session)) SessionTransitioned?.Invoke(session); }
            finally { Volatile.Write(ref _raising, false); }
        Changed?.Invoke();
    }

    /// <summary>Hands every open request back to its agent.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var watched in _watched.Values) watched.Subscription.Dispose();
            _watched.Clear();
        }
        _expiry.Dispose();
        _approvals.Dispose();
    }
}
