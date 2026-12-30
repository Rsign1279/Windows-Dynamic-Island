using Island.Core.Platform;
using Island.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Island.Core.Launcher;

/// <summary>
/// Counts launches made from Island. This is the only source for "recent" and for the usage boost; Windows' own usage
/// data is not read. The last <see cref="MaxRows"/> targets are kept.
/// </summary>
public sealed class LaunchHistory(IslandDatabase database, ILog log, TimeProvider? clock = null)
{
    internal const int MaxRows = 200;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private volatile IReadOnlyDictionary<string, LaunchItem>? _items;

    /// <summary>Launched items by id, with their counts.</summary>
    public IReadOnlyDictionary<string, LaunchItem> Items
    {
        get
        {
            if (_items is { } loaded) return loaded;
            lock (_gate) return _items ??= Read();
        }
    }

    public void Record(LaunchItem item)
    {
        var known = Items;
        lock (_gate)
        {
            var updated = item with
            {
                Pinned = false,
                LaunchCount = (known.TryGetValue(item.Id, out var before) ? before.LaunchCount : 0) + 1,
                LastLaunched = _clock.GetUtcNow(),
            };
            _items = _items!.Values.Where(i => i.Id != item.Id).Append(updated)
                .OrderByDescending(i => i.LastLaunched).Take(MaxRows).ToDictionary(i => i.Id);
            Try(() =>
            {
                using var db = database.Open();
                db.Execute(
                    """
                    INSERT INTO launches(item_id, name, kind, target, count, last_launched) VALUES($id, $name, $kind, $target, $count, $at)
                    ON CONFLICT(item_id) DO UPDATE SET name=excluded.name, kind=excluded.kind, target=excluded.target,
                        count=excluded.count, last_launched=excluded.last_launched
                    """,
                    ("$id", updated.Id), ("$name", updated.Name), ("$kind", (int)updated.Kind), ("$target", updated.Target),
                    ("$count", updated.LaunchCount), ("$at", updated.LastLaunched.Value.ToUnixTimeMilliseconds()));
                db.Execute("DELETE FROM launches WHERE item_id NOT IN (SELECT item_id FROM launches ORDER BY last_launched DESC LIMIT $max)", ("$max", MaxRows));
            });
        }
    }

    private Dictionary<string, LaunchItem> Read()
    {
        var items = new Dictionary<string, LaunchItem>();
        Try(() =>
        {
            using var db = database.Open();
            using var command = db.Command("SELECT item_id, name, kind, target, count, last_launched FROM launches");
            using var row = command.ExecuteReader();
            while (row.Read())
                items[row.GetString(0)] = new LaunchItem(row.GetString(0), row.GetString(1), (LaunchKind)row.GetInt32(2), row.GetString(3),
                    false, row.GetInt32(4), DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(5)));
        });
        return items;
    }

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            log.Error("launcher", "Launch history is unavailable", ex);
        }
    }
}
