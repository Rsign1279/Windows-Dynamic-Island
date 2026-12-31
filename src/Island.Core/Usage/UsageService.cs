using Island.Core.Platform;
using Island.Core.Settings;

namespace Island.Core.Usage;

/// <summary>
/// Refreshes every provider on its own schedule and keeps the last good reading of each. One failing or hanging
/// provider never affects another.
/// </summary>
public sealed class UsageService : IUsageService, IUsageControl, IDisposable
{
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromHours(1);
    /// <summary>While usage is on screen: how soon a changed file is read again, and how old a reading may be on opening.</summary>
    private static readonly TimeSpan ChangeDelay = TimeSpan.FromSeconds(3), OpenAge = TimeSpan.FromSeconds(30);
    /// <summary>Time synchronization moves the clock by less than this.</summary>
    private static readonly TimeSpan ClockSlack = TimeSpan.FromMinutes(1);

    private sealed class Slot(IUsageProvider provider)
    {
        public readonly IUsageProvider Provider = provider;
        public readonly SemaphoreSlim Gate = new(1, 1);
        public UsageSnapshot? Latest, LastGood;
        public Task? Running;
        public int Failures, Starts;
        public DateTimeOffset DueAt = DateTimeOffset.MinValue, LastFetch = DateTimeOffset.MinValue;
    }

    private readonly Lock _gate = new();
    private readonly List<Slot> _slots;
    private readonly ISettingsService _settings;
    private readonly ILog _log;
    private readonly TimeProvider _time;
    private readonly TimeSpan _timeout;
    private readonly UsageAlerts _alerts;
    private readonly StateFile<Dictionary<string, AlertState>> _alertFile;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly List<FileSystemWatcher> _watchers = [];
    private bool _foreground;

    public UsageService(IReadOnlyList<IUsageProvider> providers, ISettingsService settings, string stateFolder, ILog log,
        TimeProvider? time = null, TimeSpan? fetchTimeout = null)
    {
        _slots = [.. providers.Select(p => new Slot(p))];
        _settings = settings;
        _log = log;
        _time = time ?? TimeProvider.System;
        _timeout = fetchTimeout ?? TimeSpan.FromSeconds(60);
        _alertFile = new(Path.Combine(stateFolder, "usage-alerts.json"), UsageJson.Default.DictionaryStringAlertState, log);
        _alerts = new(_alertFile.Load());
        settings.Changed += OnSettingsChanged;
        foreach (var slot in _slots)
            if (slot.Provider is IPushUsageProvider push) push.Pushed += s => Publish(slot, s, fetched: false);
    }

    public event Action? Changed;
    public event Action<UsageSnapshot, UsageMetric, int>? ThresholdCrossed;

    public IReadOnlyList<UsageSnapshot> Snapshots
    {
        get
        {
            var now = _time.GetUtcNow();
            lock (_gate) return [.. _slots.Where(s => Enabled(s) && s.Latest is not null).Select(s => UsageFormat.At(s.Latest!, now))];
        }
    }

    /// <summary>Starts the background refresh. Call once.</summary>
    public void Start() => _ = Task.Run(async () =>
    {
        try
        {
            while (true)
            {
                await RefreshDueAsync(_stop.Token);
                await _wake.WaitAsync(NextDelay(), _stop.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _log.Error("usage", "Refresh loop stopped", ex); }
    });

    /// <summary>Refreshes everything now, skipping the wait after a failure but not one a provider asked for.</summary>
    public Task RefreshAsync(CancellationToken ct = default) => Task.WhenAll(_slots.Where(Enabled).Select(s => RefreshAsync(s, ct)));

    internal Task RefreshDueAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        List<Slot> due;
        lock (_gate) due = [.. _slots.Where(s => Enabled(s) && IsDue(s, now))];
        return Task.WhenAll(due.Select(s => RefreshAsync(s, ct)));
    }

    /// <summary>Until the next refresh, or the next reset that makes a shown percentage wrong.</summary>
    internal TimeSpan NextDelay()
    {
        var now = _time.GetUtcNow();
        DateTimeOffset next = now + MaxBackoff;
        bool reset = false;
        lock (_gate)
        {
            foreach (var slot in _slots.Where(Enabled))
            {
                if (IsDue(slot, now)) (next, reset) = (now, false);
                else if (slot.DueAt < next) (next, reset) = (slot.DueAt, false);
                foreach (var metric in slot.Latest?.Metrics ?? [])
                    if (metric.ResetsAt is { } at && at > now && at < next) (next, reset) = (at, true);
            }
            // The snapshots change by themselves at a reset, so make sure a refresh announces it.
            if (reset)
                foreach (var slot in _slots.Where(s => s.Failures == 0 && s.Latest?.Metrics.Any(m => m.ResetsAt == next) == true)) slot.DueAt = next;
        }
        var delay = next - now;
        return delay > TimeSpan.FromMilliseconds(100) ? delay : TimeSpan.FromMilliseconds(100);
    }

    /// <summary>
    /// A provider's files changed. While usage is on screen they are read soon; otherwise the next scheduled refresh does it.
    /// </summary>
    public void NotifySourceChanged(string providerId)
    {
        lock (_gate)
        {
            if (!_foreground || _slots.FirstOrDefault(s => s.Provider.Id == providerId) is not { Failures: 0 } slot) return;
            var soon = Later(_time.GetUtcNow(), slot.LastFetch + ChangeDelay);
            if (soon >= slot.DueAt) return;
            slot.DueAt = soon;
        }
        Wake();
    }

    public bool IsForeground
    {
        get { lock (_gate) return _foreground; }
        set
        {
            lock (_gate)
            {
                if (_foreground == value) return;
                _foreground = value;
                foreach (var watcher in _watchers) watcher.Dispose();
                _watchers.Clear();
                if (!value) return;
                var now = _time.GetUtcNow();
                foreach (var slot in _slots.Where(Enabled))
                {
                    if (slot is { Failures: 0, Latest.Status: not ProviderStatus.Unsupported } && (now - slot.LastFetch).Duration() > OpenAge) slot.DueAt = now;
                    if (slot.Provider is IFileUsageProvider files)
                        foreach (var folder in files.WatchFolders) Watch(folder, slot.Provider.Id);
                }
            }
            Wake();
        }
    }

    public IKeyedUsageProvider? Keyed(string providerId) =>
        _slots.FirstOrDefault(s => s.Provider.Id == providerId)?.Provider as IKeyedUsageProvider;

    public async Task SetKeyAsync(string providerId, string? key)
    {
        var slot = _slots.First(s => s.Provider.Id == providerId);
        await slot.Gate.WaitAsync(_stop.Token); // a refresh with the old key has to finish first
        try
        {
            ((IKeyedUsageProvider)slot.Provider).SetKey(key);
            // Readings of the previous key's account must not linger under the new one.
            lock (_gate) { slot.LastGood = null; slot.Failures = 0; }
        }
        finally { slot.Gate.Release(); }
        await RefreshAsync(slot, _stop.Token);
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        IsForeground = false;
        _stop.Cancel();
    }

    private async Task RefreshAsync(Slot slot, CancellationToken ct)
    {
        int starts = Volatile.Read(ref slot.Starts);
        await slot.Gate.WaitAsync(ct);
        try
        {
            if (slot.Starts != starts) return; // someone else's refresh, started after this request, will do
            slot.Starts++;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(_timeout);
            UsageSnapshot snapshot;
            try
            {
                // WaitAsync covers a provider that ignores its token. It must not run twice at once, though.
                if (slot.Running is { IsCompleted: false }) throw new TimeoutException();
                var fetch = Task.Run(() => slot.Provider.FetchAsync(timeout.Token), CancellationToken.None);
                slot.Running = fetch;
                snapshot = await fetch.WaitAsync(_timeout, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _log.Error("usage", $"{slot.Provider.Id} failed: {ex.GetType().Name}");
                var reason = ex is OperationCanceledException or TimeoutException ? "Reading usage took too long." : "Usage could not be read.";
                snapshot = new(slot.Provider.Id, slot.Provider.DisplayName, ProviderStatus.Error, [], null, "", reason);
            }
            Publish(slot, snapshot, fetched: true);
        }
        finally { slot.Gate.Release(); }
    }

    private void Publish(Slot slot, UsageSnapshot snapshot, bool fetched)
    {
        var now = _time.GetUtcNow();
        List<(UsageMetric Metric, int Threshold)> crossed = [];
        lock (_gate)
        {
            if (snapshot.Status == ProviderStatus.Ok)
            {
                slot.LastGood = snapshot;
                if (Enabled(slot))
                {
                    var before = _alerts.State.ToDictionary();
                    crossed = _alerts.Evaluate(UsageFormat.At(snapshot, now), _settings.Current.UsageThresholds);
                    if (!before.OrderBy(a => a.Key).SequenceEqual(_alerts.State.OrderBy(a => a.Key))) _alertFile.Save(_alerts.State);
                }
            }
            bool temporary = snapshot.Status is ProviderStatus.RateLimited or ProviderStatus.Offline or ProviderStatus.Error;
            if (!temporary && snapshot.Status != ProviderStatus.Ok) slot.LastGood = null;
            slot.Latest = temporary && slot.LastGood is { } good ? good with { Status = snapshot.Status, Message = snapshot.Message } : snapshot;

            if (fetched)
            {
                slot.LastFetch = now;
                slot.Failures = temporary ? slot.Failures + 1 : 0;
                slot.DueAt = snapshot.Status == ProviderStatus.Unsupported ? DateTimeOffset.MaxValue : now + Backoff(slot.Failures);
            }
        }
        Raise(() => Changed?.Invoke());
        foreach (var (metric, threshold) in crossed) Raise(() => ThresholdCrossed?.Invoke(snapshot, metric, threshold));
    }

    /// <summary>A last reading in the future means the clock was set back. Waiting for it to catch up could take days.</summary>
    private static bool IsDue(Slot slot, DateTimeOffset now) =>
        slot.DueAt <= now || (slot.LastFetch - now > ClockSlack && slot.DueAt != DateTimeOffset.MaxValue);

    /// <summary>The interval, doubled for each failure in a row, up to an hour or the interval if that is longer.</summary>
    private TimeSpan Backoff(int failures)
    {
        var interval = Interval;
        var wait = interval * Math.Pow(2, Math.Min(failures, 10));
        return wait <= MaxBackoff ? wait : interval > MaxBackoff ? interval : MaxBackoff;
    }

    private TimeSpan Interval => TimeSpan.FromMinutes(Math.Clamp(_settings.Current.UsageRefreshMinutes, 1, 24 * 60));

    private bool Enabled(Slot slot) => !_settings.Current.DisabledUsageProviders.Contains(slot.Provider.Id);

    private void OnSettingsChanged(IslandSettings before, IslandSettings after)
    {
        if (before.UsageRefreshMinutes == after.UsageRefreshMinutes
            && before.DisabledUsageProviders.SequenceEqual(after.DisabledUsageProviders)) return;
        lock (_gate)
            foreach (var slot in _slots.Where(s => s.Failures == 0 && s.DueAt != DateTimeOffset.MaxValue && s.LastFetch != DateTimeOffset.MinValue))
                slot.DueAt = slot.LastFetch + Interval;
        Wake();
        Raise(() => Changed?.Invoke());
    }

    /// <summary>A listener's bug must not stop the refresh loop or the caller that pushed a reading.</summary>
    private void Raise(Action raise)
    {
        try { raise(); }
        catch (Exception ex) { _log.Error("usage", "A listener failed", ex); }
    }

    private void Watch(string folder, string providerId)
    {
        if (!Directory.Exists(folder)) return;
        try
        {
            var watcher = new FileSystemWatcher(folder, "*.jsonl")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            watcher.Changed += (_, _) => NotifySourceChanged(providerId);
            watcher.Created += (_, _) => NotifySourceChanged(providerId);
            watcher.Error += (_, _) => NotifySourceChanged(providerId); // events were lost, so assume a change
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            _log.Error("usage", $"Cannot watch the files of {providerId}", ex);
        }
    }

    private void Wake()
    {
        try { _wake.Release(); }
        catch (SemaphoreFullException) { } // already awake
    }

    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
