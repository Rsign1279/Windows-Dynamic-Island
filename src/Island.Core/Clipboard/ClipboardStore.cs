using System.Security.Cryptography;
using System.Text;
using Island.Core.Platform;
using Island.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Island.Core.Clipboard;

/// <summary>How much unpinned history to keep. Pinned items are never evicted.</summary>
public sealed record ClipRetention(int MaxItems, TimeSpan MaxAge);

/// <summary>
/// Encrypted clipboard history. Payloads are encrypted, so SQL cannot search them: the bounded text history is
/// decrypted into memory on first use and searched there. Images stay on disk until they are loaded.
/// Not encrypted: kind, size, time, pin state, source executable name and image dimensions.
/// Reads never block on writes. Members throw on storage or encryption failure.
/// </summary>
public sealed class ClipboardStore(IslandDatabase database, IDataProtector protector, ILog log, TimeProvider? clock = null)
{
    // Per-kind totals on top of the item count. Text is also held in memory, so its budget is smaller.
    internal const long MaxTextBytes = 16L * 1024 * 1024, MaxImageBytes = 128L * 1024 * 1024;
    private const string HashKeyName = "clip_hash_key";

    private sealed record Entry(ClipItem Item, long Size, bool Readable);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _write = new();
    private byte[] _hashKey = [];
    /// <summary>Newest first; replaced, never mutated.</summary>
    private volatile Entry[]? _entries;

    /// <summary>Case-insensitive substring match on every whitespace-separated term. Pinned items come first.</summary>
    public IReadOnlyList<ClipItem> Search(string? query, int limit = 100)
    {
        var terms = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return Entries()
            .Where(e => e.Readable && terms.All(t => Matches(e.Item, t)))
            .OrderByDescending(e => e.Item.Pinned)
            .Take(Math.Max(0, limit))
            .Select(e => e.Item)
            .ToArray();
    }

    private static bool Matches(ClipItem item, string term) =>
        (item.Text ?? item.Preview).Contains(term, StringComparison.OrdinalIgnoreCase);

    /// <summary>The item including image bytes, or null when it no longer exists.</summary>
    public ClipItem? Load(long id)
    {
        if (Array.Find(Entries(), e => e.Item.Id == id && e.Readable) is not { Item: var item }) return null;
        if (item.Kind != ClipKind.Image) return item;
        using var db = database.Open();
        return db.Scalar("SELECT payload FROM clips WHERE id=$id", ("$id", id)) is byte[] payload
            ? item with { ImagePng = protector.Unprotect(payload) }
            : null;
    }

    /// <summary>Stores new content, or moves an identical existing item to the top.</summary>
    public void Add(ClipContent content, ClipRetention retention)
    {
        var entries = Entries();
        var plaintext = content.ImagePng ?? Encoding.UTF8.GetBytes(content.Text ?? "");
        if (plaintext.Length == 0) return;
        var hash = Hash(content.Kind, plaintext);
        if (Array.Find(entries, e => e.Item.ContentHash == hash) is { } existing)
        {
            Touch(existing.Item.Id);
            return;
        }

        string? label = null;
        if (content.ImagePng is { } png)
        {
            if (!Png.TryMeasure(png, out var width, out var height, out _)) return;
            label = $"Image {width} × {height}";
        }
        var payload = protector.Protect(plaintext); // slow for images, so outside the lock
        var now = Now();
        lock (_write)
        {
            using var db = database.Open();
            var id = (long)db.Scalar(
                """
                INSERT INTO clips(kind, payload, label, hash, size, copied_at, source_app)
                VALUES($kind, $payload, $label, $hash, $size, $at, $app)
                ON CONFLICT(hash) DO UPDATE SET copied_at=excluded.copied_at RETURNING id
                """,
                ("$kind", (int)content.Kind), ("$payload", payload), ("$label", label), ("$hash", hash),
                ("$size", plaintext.Length), ("$at", now.ToUnixTimeMilliseconds()), ("$app", content.SourceApp))!;
            var item = new ClipItem(id, content.Kind, label ?? Preview(content.Kind, content.Text!), content.Text, null,
                hash, now, false, content.SourceApp);
            _entries = [new Entry(item, plaintext.Length, true), .. _entries!.Where(e => e.Item.Id != id)];
            PruneLocked(db, retention);
        }
    }

    /// <summary>Makes the item the most recent one.</summary>
    public void Touch(long id)
    {
        Entries();
        lock (_write)
        {
            if (Array.Find(_entries!, e => e.Item.Id == id) is not { } entry) return;
            var now = Now();
            using var db = database.Open();
            db.Execute("UPDATE clips SET copied_at=$at WHERE id=$id", ("$at", now.ToUnixTimeMilliseconds()), ("$id", id));
            _entries = [entry with { Item = entry.Item with { CopiedAt = now } }, .. _entries!.Where(e => e.Item.Id != id)];
        }
    }

    public void SetPinned(long id, bool pinned)
    {
        Entries();
        lock (_write)
        {
            using var db = database.Open();
            db.Execute("UPDATE clips SET pinned=$pinned WHERE id=$id", ("$pinned", pinned), ("$id", id));
            _entries = [.. _entries!.Select(e => e.Item.Id == id ? e with { Item = e.Item with { Pinned = pinned } } : e)];
        }
    }

    public void Delete(long id) => DeleteWhere(e => e.Item.Id == id);

    public void Clear(bool includePinned) => DeleteWhere(e => includePinned || !e.Item.Pinned);

    /// <summary>Applies retention. Returns whether anything was removed.</summary>
    public bool Prune(ClipRetention retention)
    {
        Entries();
        lock (_write)
        {
            using var db = database.Open();
            return PruneLocked(db, retention);
        }
    }

    private bool PruneLocked(SqliteConnection db, ClipRetention retention)
    {
        var oldest = _clock.GetUtcNow() - retention.MaxAge;
        int count = 0;
        long text = 0, images = 0;
        var expired = _entries!.Where(e =>
        {
            if (e.Item.Pinned) return false;
            var overBudget = e.Item.Kind == ClipKind.Image ? (images += e.Size) > MaxImageBytes : (text += e.Size) > MaxTextBytes;
            return ++count > retention.MaxItems || overBudget || e.Item.CopiedAt < oldest;
        }).Select(e => e.Item.Id).ToHashSet();
        Remove(db, expired);
        return expired.Count > 0;
    }

    private void DeleteWhere(Func<Entry, bool> match)
    {
        Entries();
        lock (_write)
        {
            using var db = database.Open();
            Remove(db, _entries!.Where(match).Select(e => e.Item.Id).ToHashSet());
        }
    }

    private void Remove(SqliteConnection db, HashSet<long> doomed)
    {
        if (doomed.Count == 0) return;
        using (var tx = db.BeginTransaction())
        {
            foreach (var id in doomed) db.Execute("DELETE FROM clips WHERE id=$id", ("$id", id));
            tx.Commit();
        }
        _entries = [.. _entries!.Where(e => !doomed.Contains(e.Item.Id))];
        // Deleted pages would otherwise survive in the write-ahead log.
        db.Execute("PRAGMA wal_checkpoint(TRUNCATE)");
    }

    private Entry[] Entries()
    {
        if (_entries is { } loaded) return loaded;
        lock (_write) return _entries ??= LoadAll();
    }

    private Entry[] LoadAll()
    {
        using var db = database.Open();
        _hashKey = LoadHashKey(db);
        var entries = new List<Entry>();
        var unreadable = 0;
        using var command = db.Command(
            $"""
            SELECT id, kind, label, hash, size, copied_at, pinned, source_app, CASE kind WHEN {(int)ClipKind.Image} THEN NULL ELSE payload END
            FROM clips ORDER BY copied_at DESC, id DESC
            """);
        using var row = command.ExecuteReader();
        while (row.Read())
        {
            var kind = (ClipKind)row.GetInt32(1);
            string? text = null;
            var readable = true;
            if (kind != ClipKind.Image)
            {
                // A failure can be temporary (a roamed profile, a domain password reset), so the row stays until retention
                // removes it, but it is not shown.
                try { text = Encoding.UTF8.GetString(protector.Unprotect(row.GetFieldValue<byte[]>(8))); }
                catch (CryptographicException) { readable = false; unreadable++; }
            }
            var item = new ClipItem(row.GetInt64(0), kind, row.IsDBNull(2) ? Preview(kind, text ?? "") : row.GetString(2), text, null,
                row.GetString(3), DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(5)), row.GetBoolean(6), row.IsDBNull(7) ? null : row.GetString(7));
            entries.Add(new Entry(item, row.GetInt64(4), readable));
        }
        if (unreadable > 0) log.Error("clipboard", $"{unreadable} items could not be decrypted and are hidden");
        return [.. entries];
    }

    private byte[] LoadHashKey(SqliteConnection db)
    {
        if (db.Scalar("SELECT value FROM meta WHERE key=$key", ("$key", HashKeyName)) is byte[] stored)
        {
            try { return protector.Unprotect(stored); }
            catch (CryptographicException) { log.Error("clipboard", "The hash key could not be decrypted; creating a new one"); }
        }
        var key = RandomNumberGenerator.GetBytes(32);
        db.Execute("INSERT OR REPLACE INTO meta(key, value) VALUES($key, $value)", ("$key", HashKeyName), ("$value", protector.Protect(key)));
        return key;
    }

    /// <summary>Keyed: a plain hash of a short secret in the database could be reversed by guessing.</summary>
    private string Hash(ClipKind kind, byte[] plaintext)
    {
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, _hashKey);
        hmac.AppendData([(byte)kind]);
        hmac.AppendData(plaintext);
        return Convert.ToHexString(hmac.GetHashAndReset());
    }

    private DateTimeOffset Now() => DateTimeOffset.FromUnixTimeMilliseconds(_clock.GetUtcNow().ToUnixTimeMilliseconds());

    private static string Preview(ClipKind kind, string text)
    {
        if (kind != ClipKind.Files) return DisplayText.Clean(text, 160);
        var paths = text.Split('\n');
        var first = DisplayText.Clean(paths[0].TrimEnd('\\').Split('\\')[^1], 120);
        return paths.Length > 1 ? $"{first} and {paths.Length - 1} more" : first;
    }
}
