namespace Island.Core.Agents;

/// <summary>
/// Holds the requests the user can see. A decision applies to one request id, once, and only until the request expires.
/// Every other way out (timeout, disconnect, shutdown, a repeated id, too many requests) is <see cref="ApprovalDecision.Defer"/>.
/// </summary>
internal sealed class ApprovalBroker(TimeProvider time) : IDisposable
{
    public const int MaxPending = 16;

    private sealed record Entry(ApprovalRequest Request, TaskCompletionSource<ApprovalDecision> Result)
    {
        public ITimer? Timer { get; set; }
    }

    private readonly Lock _gate = new();
    private readonly List<Entry> _entries = [];
    private bool _disposed;

    /// <summary>Oldest first.</summary>
    public ApprovalRequest[] Pending { get { lock (_gate) return [.. _entries.Select(e => e.Request)]; } }

    /// <summary>Raised on any thread, outside any lock.</summary>
    public event Action? Changed;

    /// <summary>
    /// Shows a request until it is resolved, withdrawn or expired. For a request that only the agent itself can answer,
    /// the caller ignores the result.
    /// </summary>
    public Task<ApprovalDecision> SubmitAsync(ApprovalRequest request, CancellationToken ct)
    {
        var entry = new Entry(request, new(TaskCreationOptions.RunContinuationsAsynchronously));
        var remaining = request.ExpiresAt - time.GetUtcNow();
        lock (_gate)
        {
            if (_disposed || ct.IsCancellationRequested || remaining <= TimeSpan.Zero || _entries.Count >= MaxPending
                || _entries.Exists(e => e.Request.Id == request.Id))
                return Task.FromResult(ApprovalDecision.Defer);
            _entries.Add(entry);
        }
        entry.Timer = time.CreateTimer(_ => Withdraw(request.Id), null, remaining, Timeout.InfiniteTimeSpan);
        var registration = ct.Register(() => Withdraw(request.Id));
        _ = entry.Result.Task.ContinueWith(_ => { entry.Timer.Dispose(); registration.Dispose(); }, TaskScheduler.Default);
        Changed?.Invoke();
        return entry.Result.Task;
    }

    /// <summary>False when the request is gone, has expired, or cannot be decided here.</summary>
    public bool Resolve(string id, ApprovalDecision decision)
    {
        lock (_gate)
        {
            var i = _entries.FindIndex(e => e.Request.Id == id);
            if (i < 0) return false;
            var entry = _entries[i];
            if (decision != ApprovalDecision.Defer && (!entry.Request.SupportsDirectDecision || time.GetUtcNow() >= entry.Request.ExpiresAt)) return false;
            _entries.RemoveAt(i);
            entry.Result.SetResult(decision);
        }
        Changed?.Invoke();
        return true;
    }

    public void Withdraw(string id) => Resolve(id, ApprovalDecision.Defer);

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var entry in _entries) entry.Result.SetResult(ApprovalDecision.Defer);
            _entries.Clear();
        }
    }
}
