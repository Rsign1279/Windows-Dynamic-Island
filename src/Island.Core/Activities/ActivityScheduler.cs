using Island.Core.Settings;

namespace Island.Core.Activities;

/// <summary>
/// Decides what the island shows. Rules, in order:
/// 1. A drag, then a panel the user opened, always wins. Background events only change the satellites.
/// 2. Otherwise the highest priority wins; ties go to the newest post.
/// 3. A transient's lifetime only runs while it is on screen, and pauses while hovered, so nothing expires unseen.
/// 4. When the primary is withdrawn or expires, the next live activity comes back by itself.
/// 5. Quiet mode and fullscreen filter what may appear, but never discard ongoing activities.
/// Thread-safe. <see cref="Changed"/> is raised outside the lock, on whichever thread caused the change.
/// </summary>
public sealed class ActivityScheduler : IDisposable
{
    public const int MaxQueuedTransients = 12;
    public const int MaxSatellites = 3;

    private sealed class Entry
    {
        public required Activity Activity;
        public required long Order;
        public TimeSpan? Remaining;
        public bool Dismissed;
    }

    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly ITimer _timer;
    private readonly Dictionary<string, Entry> _entries = [];
    private long _order;
    private ActivityKind _userKind = ActivityKind.None;
    private bool _dragging, _hover, _fullscreen, _disposed;
    private QuietMode _quiet;
    private FullscreenBehavior _fullscreenBehavior = FullscreenBehavior.ShowUrgentOnly;
    private string? _runningId;
    private long _runningSince;
    private IslandPresentation _current = IslandPresentation.Dormant;

    public ActivityScheduler(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _timer = _time.CreateTimer(_ => Mutate(() => { }), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public event Action<IslandPresentation>? Changed;

    public IslandPresentation Current { get { lock (_gate) return _current; } }

    /// <summary>Adds an activity, or updates the one with the same id.</summary>
    public void Post(Activity activity) => Mutate(() =>
    {
        if (_entries.TryGetValue(activity.Id, out var existing))
        {
            // A repeated event re-surfaces a dismissed activity only if it became more important.
            if (activity.Priority > existing.Activity.Priority) existing.Dismissed = false;
            if (activity.Priority != existing.Activity.Priority) existing.Order = ++_order;
            existing.Activity = activity;
            existing.Remaining = activity.Lifetime;
            if (_runningId == activity.Id) _runningSince = _time.GetTimestamp();
            return;
        }
        _entries[activity.Id] = new Entry { Activity = activity, Order = ++_order, Remaining = activity.Lifetime };
        TrimTransients();
    });

    public void Withdraw(string id) => Mutate(() => Remove(id));

    /// <summary>The user waved it away. Ongoing activities stay as satellites; transients are dropped.</summary>
    public void Dismiss(string id) => Mutate(() =>
    {
        if (!_entries.TryGetValue(id, out var e)) return;
        if (e.Activity.Lifetime is null) e.Dismissed = true; else Remove(id);
    });

    public void OpenUser(ActivityKind kind) => Mutate(() => _userKind = kind);
    public void CloseUser() => Mutate(() => { _userKind = ActivityKind.None; _hover = false; });
    public ActivityKind UserKind { get { lock (_gate) return _userKind; } }

    /// <summary>A drag temporarily covers an open panel; ending it returns to that panel.</summary>
    public void BeginDrag() => Mutate(() => _dragging = true);
    public void EndDrag(bool dropped) => Mutate(() =>
    {
        _dragging = false;
        if (dropped) _userKind = ActivityKind.FileShelf;
    });

    public void SetHover(bool hover) => Mutate(() => _hover = hover);
    public void SetFullscreen(bool fullscreen) => Mutate(() => _fullscreen = fullscreen);
    public void Configure(QuietMode quiet, FullscreenBehavior fullscreen) => Mutate(() => (_quiet, _fullscreenBehavior) = (quiet, fullscreen));

    private void Remove(string id)
    {
        if (!_entries.Remove(id, out var e)) return;
        // Nothing left to review: do not strand the user on an empty approval panel.
        if (_userKind == ActivityKind.Approval && e.Activity.Kind == ActivityKind.Approval
            && !_entries.Values.Any(x => x.Activity.Kind == ActivityKind.Approval))
            _userKind = ActivityKind.None;
    }

    private void TrimTransients()
    {
        var transients = _entries.Values.Where(e => e.Activity.Lifetime is not null).ToList();
        if (transients.Count <= MaxQueuedTransients) return;
        var victim = transients.Where(e => e.Activity.Id != _runningId)
            .OrderBy(e => e.Activity.Priority).ThenBy(e => e.Order).First();
        _entries.Remove(victim.Activity.Id);
    }

    private void Mutate(Action change)
    {
        IslandPresentation next;
        lock (_gate)
        {
            if (_disposed) return;
            ChargeRunning();
            change();
            next = Compute();
            StartRunning(next);
            if (Same(next, _current)) return;
            _current = next;
        }
        Changed?.Invoke(next);
    }

    /// <summary>Deducts on-screen time from the visible transient and removes it once used up.</summary>
    private void ChargeRunning()
    {
        if (_runningId is not { } id) return;
        _runningId = null;
        if (!_entries.TryGetValue(id, out var e) || e.Remaining is not { } left) return;
        left -= _time.GetElapsedTime(_runningSince);
        e.Remaining = left;
        if (left <= TimeSpan.Zero) Remove(id);
    }

    private void StartRunning(IslandPresentation p)
    {
        _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        if (p.Primary is null || p.IsUserSession || _hover) return;
        if (!_entries.TryGetValue(p.Primary.Id, out var e) || e.Remaining is not { } left) return;
        _runningId = p.Primary.Id;
        _runningSince = _time.GetTimestamp();
        // Round up so the timer never fires a fraction early and has to be armed again.
        _timer.Change(TimeSpan.FromMilliseconds(Math.Ceiling(left.TotalMilliseconds) + 1), Timeout.InfiniteTimeSpan);
    }

    private IslandPresentation Compute()
    {
        if (_dragging) return User(ActivityKind.FileShelf, IslandSize.Peek);
        if (_userKind != ActivityKind.None) return User(_userKind, IslandSize.Expanded);

        var live = Live().Where(Admitted).ToList();
        if (live.Count == 0) return Hidden ? IslandPresentation.Dormant : HoverHome();
        var primary = live[0].Activity;
        var size = _hover && primary.PreferredSize == IslandSize.Compact ? IslandSize.Peek : primary.PreferredSize;
        return new(primary, size, Satellites(primary), false);
    }

    private IslandPresentation HoverHome() => _hover
        ? new(new("home", ActivityKind.Home, ActivityPriority.Ambient, IslandSize.Compact, "Home"), IslandSize.Compact, [], false)
        : IslandPresentation.Dormant;

    private IslandPresentation User(ActivityKind kind, IslandSize size)
    {
        var existing = Live(includeDismissed: true).FirstOrDefault(e => e.Activity.Kind == kind)?.Activity;
        var primary = existing ?? new Activity($"user:{kind}", kind, ActivityPriority.UserInteraction, size, kind.ToString());
        return new(primary, size, Satellites(primary), true);
    }

    private IEnumerable<Entry> Live(bool includeDismissed = false) => _entries.Values
        .Where(e => includeDismissed || !e.Dismissed)
        .OrderByDescending(e => e.Activity.Priority)
        // Approvals are answered first come, first served; a newcomer must not swap the one on screen.
        .ThenBy(e => e.Activity.Priority == ActivityPriority.Approval ? e.Order : -e.Order);

    private bool Hidden => _fullscreen && _fullscreenBehavior != FullscreenBehavior.AlwaysShow;

    private bool Admitted(Entry e)
    {
        var a = e.Activity;
        if (_fullscreen && _fullscreenBehavior == FullscreenBehavior.Hide) return false;
        if (Hidden && a.Priority < ActivityPriority.Approval) return false;
        if (a.Priority <= ActivityPriority.Ambient) return true;
        return _quiet switch
        {
            QuietMode.Silent => false,
            QuietMode.ApprovalsOnly => a.Priority >= ActivityPriority.Approval,
            _ => true,
        };
    }

    /// <summary>One indicator per kind. Dismissed and quieted approvals still show here, so they are never lost.</summary>
    private IReadOnlyList<Activity> Satellites(Activity primary)
    {
        if (Hidden && _userKind == ActivityKind.None && !_dragging) return [];
        return [.. Live(includeDismissed: true)
            .Where(e => e.Activity.Kind != primary.Kind && (e.Activity.Lifetime is null || Admitted(e)))
            .DistinctBy(e => e.Activity.Kind).Take(MaxSatellites).Select(e => e.Activity)];
    }

    private static bool Same(IslandPresentation a, IslandPresentation b) =>
        a.Primary == b.Primary && a.Size == b.Size && a.IsUserSession == b.IsUserSession && a.Satellites.SequenceEqual(b.Satellites);

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        _timer.Dispose();
    }
}
