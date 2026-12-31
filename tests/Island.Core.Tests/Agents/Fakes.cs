using System.Text.Json;
using Island.Core.Agents;
using Island.Core.Ipc;
using Island.Core.Settings;

namespace Island.Core.Tests.Agents;

/// <summary>A clock that only moves when told to, and fires timers on the way.</summary>
internal sealed class ManualTime : TimeProvider
{
    private readonly List<ManualTimer> _timers = [];
    public DateTimeOffset Now { get; private set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;

    /// <summary>The user or time synchronization sets the clock. Timers count elapsed time, so they are not affected.</summary>
    public void SetBack(TimeSpan by)
    {
        Now -= by;
        lock (_timers) foreach (var t in _timers) t.Shift(-by);
    }

    public void Advance(TimeSpan by)
    {
        var end = Now + by;
        while (true)
        {
            ManualTimer? next;
            lock (_timers) next = _timers.Where(t => t.Due <= end).MinBy(t => t.Due);
            if (next is null) break;
            Now = next.Due > Now ? next.Due : Now;
            next.Fire();
        }
        Now = end;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, () => callback(state));
        lock (_timers) _timers.Add(timer);
        timer.Change(dueTime, period);
        return timer;
    }

    private sealed class ManualTimer(ManualTime owner, Action fire) : ITimer
    {
        public DateTimeOffset Due { get; private set; } = DateTimeOffset.MaxValue;
        public void Fire() { Due = DateTimeOffset.MaxValue; fire(); }
        public void Shift(TimeSpan by) { if (Due != DateTimeOffset.MaxValue) Due += by; }
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            // As the real one does.
            ArgumentOutOfRangeException.ThrowIfGreaterThan(dueTime.TotalMilliseconds, uint.MaxValue - 1);
            Due = dueTime == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : owner.Now + dueTime;
            return true;
        }
        public void Dispose() { lock (owner._timers) owner._timers.Remove(this); }
        public ValueTask DisposeAsync() { Dispose(); return default; }
    }
}

internal sealed class FakeSettings : ISettingsService
{
    public IslandSettings Current { get; set; } = new();
    public event Action<IslandSettings, IslandSettings>? Changed { add { } remove { } }
    public void Update(Func<IslandSettings, IslandSettings> change) => Current = change(Current);
}

internal sealed class FakeProcesses : IProcessWatcher
{
    private readonly Dictionary<int, Action> _exits = [];
    public HashSet<int> Unwatchable { get; } = [];
    public int Active => _exits.Count;

    public IDisposable? Watch(int pid, DateTimeOffset? started, Action exited)
    {
        if (Unwatchable.Contains(pid)) return null;
        _exits[pid] = exited;
        return new Subscription(() => _exits.Remove(pid));
    }

    public void Exit(int pid) => _exits[pid]();

    private sealed class Subscription(Action dispose) : IDisposable { public void Dispose() => dispose(); }
}

internal static class Payloads
{
    public static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    /// <summary>A Claude Code or Codex payload; <paramref name="more"/> is a list of further JSON members.</summary>
    public static HookMessage Hook(string name, string more = "", DateTimeOffset? at = null, string session = "s1", int? pid = null,
        string provider = "claude", bool truncated = false) => new()
    {
        Provider = provider,
        Kind = name == "PermissionRequest" ? HookKind.Permission : HookKind.Event,
        Timestamp = at ?? DateTimeOffset.UnixEpoch, AgentPid = pid, Truncated = truncated,
        Payload = Json($$"""{"session_id":"{{session}}","cwd":"C:\\src\\island-windows","hook_event_name":"{{name}}"{{(more == "" ? "" : "," + more)}}}"""),
    };

    public const string BashInput = """ "tool_name":"Bash","tool_input":{"command":"rm -rf node_modules","description":"Clean up"} """;
}
