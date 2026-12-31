using Island.Core.Clipboard;
using Island.Core.Platform;
using Island.Core.Settings;
using Island.Core.Storage;

namespace Island.Core.Shelf;

/// <summary>
/// Holds references to files and folders. Paths are only probed on background threads and with a timeout, so a dead
/// network share cannot stall the island. With <see cref="IslandSettings.ShelfPersistent"/> the paths (never contents)
/// are kept in the database, otherwise the shelf is empty after a restart.
/// </summary>
public sealed class ShelfService : IShelfService, IDisposable
{
    public const int MaxItems = 100;

    private readonly IFileShell _shell;
    private readonly ISettingsService _settings;
    private readonly IslandDatabase _database;
    private readonly ILog _log;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _timeout;
    private readonly Lock _gate = new();
    /// <summary>A blocked probe is awaited again instead of started again, so refreshes cannot pile up threads.</summary>
    private readonly Dictionary<string, Task<PathProbe>> _probes = new(StringComparer.OrdinalIgnoreCase);
    private volatile IReadOnlyList<ShelfItem> _items = [];
    private Task _save = Task.CompletedTask;

    public ShelfService(IFileShell shell, ISettingsService settings, IslandDatabase database, ILog log,
        TimeProvider? clock = null, TimeSpan? probeTimeout = null)
    {
        (_shell, _settings, _database, _log) = (shell, settings, database, log);
        _clock = clock ?? TimeProvider.System;
        _timeout = probeTimeout ?? TimeSpan.FromSeconds(2);
        // First in the save queue: opening the database can take a moment, and later saves must not overtake the load.
        // Under the lock, or the save that Restore queues could be forgotten again by this assignment.
        lock (_gate)
        {
            if (settings.Current.ShelfPersistent) _save = Task.Run(Restore);
            else QueueSave([]); // paths may be left if ISLAND ended before it could delete them
        }
        settings.Changed += OnSettingsChanged;
    }

    public IReadOnlyList<ShelfItem> Items => _items;
    public event Action? Changed;

    public async Task<int> AddAsync(IEnumerable<string> paths)
    {
        var known = _items.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<string>();
        foreach (var input in paths)
        {
            if (candidates.Count == MaxItems) break;
            if (WindowsPath.TryNormalize(input, out var path) && known.Add(path)) candidates.Add(path);
        }
        var probes = await ProbeAsync(candidates).ConfigureAwait(false);

        var added = 0;
        lock (_gate)
        {
            var items = _items.ToList();
            foreach (var path in candidates)
            {
                var probe = probes[path];
                if (probe.Status == ShelfItemStatus.Missing || items.Count >= MaxItems
                    || items.Exists(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
                items.Add(new ShelfItem(Guid.NewGuid().ToString("N"), path, DisplayText.Clean(WindowsPath.Name(path), 120), probe.IsFolder,
                    probe.SizeBytes, probe.IsNetworkPath, probe.Status, _clock.GetUtcNow()));
                added++;
            }
            if (added > 0) SetItems(items);
        }
        if (added > 0) Changed?.Invoke();
        return added;
    }

    public void Remove(string id) => Drop(i => i.Id == id);
    public void Clear() => Drop(_ => true);

    private void Drop(Func<ShelfItem, bool> match)
    {
        lock (_gate)
        {
            var kept = _items.Where(i => !match(i)).ToList();
            if (kept.Count == _items.Count) return;
            SetItems(kept);
        }
        Changed?.Invoke();
    }

    public async Task RefreshStatusAsync()
    {
        var probes = await ProbeAsync(_items.Select(i => i.Path)).ConfigureAwait(false);
        lock (_gate)
        {
            var updated = _items.Select(i => probes.TryGetValue(i.Path, out var p)
                // An unreachable path says nothing about what it was, so keep the last known kind and size.
                ? p.Status == ShelfItemStatus.Available
                    ? i with { Status = p.Status, IsFolder = p.IsFolder, SizeBytes = p.SizeBytes, IsNetworkPath = p.IsNetworkPath }
                    : i with { Status = p.Status }
                : i).ToList();
            if (updated.SequenceEqual(_items)) return;
            _items = updated;
        }
        Changed?.Invoke();
    }

    /// <summary>A folder named like a program asks too, because a file may have taken its place since it was checked.</summary>
    public bool CanRunCode(ShelfItem item) => (!item.IsFolder || RiskyFileTypes.Contains(item.Path)) && _shell.CanRunCode(item.Path);
    public Task<string?> OpenAsync(ShelfItem item) => _shell.OpenAsync(item.Path);
    public Task<string?> RevealAsync(ShelfItem item) => _shell.RevealAsync(item.Path);
    public Task<byte[]?> GetImageAsync(ShelfItem item, int size) =>
        RiskyFileTypes.CanNameRemoteIcon(item.Path) ? Task.FromResult<byte[]?>(null) : _shell.GetImageAsync(item.Path, size);

    /// <summary>Roots in parallel; within a root one at a time, giving up on the root after the first timeout.</summary>
    private async Task<Dictionary<string, PathProbe>> ProbeAsync(IEnumerable<string> paths)
    {
        var results = await Task.WhenAll(paths.GroupBy(WindowsPath.Root, StringComparer.OrdinalIgnoreCase).Select(async group =>
        {
            var found = new List<(string Path, PathProbe Probe)>();
            var dead = false;
            foreach (var path in group)
            {
                var probe = dead ? null : await ProbeAsync(path).ConfigureAwait(false);
                dead = probe is null;
                found.Add((path, probe ?? new PathProbe(ShelfItemStatus.Inaccessible, IsNetworkPath: WindowsPath.IsUnc(path))));
            }
            return found;
        })).ConfigureAwait(false);
        return results.SelectMany(r => r).ToDictionary(r => r.Path, r => r.Probe, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Null on timeout.</summary>
    private async Task<PathProbe?> ProbeAsync(string path)
    {
        Task<PathProbe>? probe;
        lock (_probes)
        {
            // A dedicated thread: a blocked SMB call must not occupy the thread pool.
            if (!_probes.TryGetValue(path, out probe) || probe.IsCompleted)
                _probes[path] = probe = Task.Factory.StartNew(() => _shell.Probe(path), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
        try
        {
            var result = await probe.WaitAsync(_timeout).ConfigureAwait(false);
            lock (_probes) _probes.Remove(path);
            return result;
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    // Persistence

    private void SetItems(IReadOnlyList<ShelfItem> items)
    {
        _items = items;
        if (_settings.Current.ShelfPersistent) QueueSave(items);
    }

    private void OnSettingsChanged(IslandSettings before, IslandSettings after)
    {
        if (before.ShelfPersistent == after.ShelfPersistent) return;
        lock (_gate) QueueSave(after.ShelfPersistent ? _items : []);
    }

    /// <summary>In order and off the calling thread, which is usually the UI thread.</summary>
    private void QueueSave(IReadOnlyList<ShelfItem> items) =>
        _save = _save.ContinueWith(_ => Storage("save", () => WriteAll(items)), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);

    private void Restore()
    {
        if (Storage("load", ReadAll) is not { Count: > 0 } stored) return;
        lock (_gate)
        {
            var paths = stored.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            SetItems([.. stored, .. _items.Where(i => !paths.Contains(i.Path))]);
        }
        Changed?.Invoke();
    }

    private List<ShelfItem> ReadAll()
    {
        using var db = _database.Open();
        using var command = db.Command("SELECT path, is_folder, added_at FROM shelf ORDER BY position LIMIT $max", ("$max", MaxItems));
        using var row = command.ExecuteReader();
        var items = new List<ShelfItem>();
        while (row.Read())
        {
            if (!WindowsPath.TryNormalize(row.GetString(0), out var path)) continue;
            items.Add(new ShelfItem(Guid.NewGuid().ToString("N"), path, DisplayText.Clean(WindowsPath.Name(path), 120), row.GetBoolean(1), null,
                WindowsPath.IsUnc(path), ShelfItemStatus.Unchecked, DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(2))));
        }
        return items;
    }

    private object? WriteAll(IReadOnlyList<ShelfItem> items)
    {
        using var db = _database.Open();
        using var tx = db.BeginTransaction();
        db.Execute("DELETE FROM shelf");
        for (var i = 0; i < items.Count; i++)
            db.Execute("INSERT INTO shelf(position, path, is_folder, added_at) VALUES($i, $path, $folder, $at)",
                ("$i", i), ("$path", items[i].Path), ("$folder", items[i].IsFolder), ("$at", items[i].AddedAt.ToUnixTimeMilliseconds()));
        tx.Commit();
        return null;
    }

    private T? Storage<T>(string operation, Func<T> action) where T : class?
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (IslandDatabase.IsStorageFailure(ex))
        {
            _log.Error("shelf", $"Could not {operation} the shelf", ex);
            return null;
        }
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        Task pending;
        lock (_gate) pending = _save;
        pending.Wait(TimeSpan.FromSeconds(2));
    }
}
