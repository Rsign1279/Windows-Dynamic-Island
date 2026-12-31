using Island.Core.Platform;
using Microsoft.Data.Sqlite;

namespace Island.Core.Storage;

/// <summary>
/// The local SQLite file. It is opened on first use, so constructing this is free. Every operation takes its own
/// pooled connection from <see cref="Open"/>; WAL plus the busy timeout make concurrent use safe.
/// </summary>
public sealed class IslandDatabase(AppPaths paths, ILog log) : IDisposable
{
    private const int Corrupt = 11, NotADatabase = 26;

    /// <summary>Index + 1 is the schema version. Append only; never edit a released entry.</summary>
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE meta(key TEXT PRIMARY KEY, value BLOB NOT NULL) WITHOUT ROWID;
        CREATE TABLE clips(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            kind INTEGER NOT NULL,
            payload BLOB NOT NULL,          -- encrypted
            label TEXT,                     -- image dimensions; never content
            hash TEXT NOT NULL UNIQUE,      -- keyed, so it cannot be used to guess the content
            size INTEGER NOT NULL,
            copied_at INTEGER NOT NULL,
            pinned INTEGER NOT NULL DEFAULT 0,
            source_app TEXT);
        CREATE TABLE shelf(
            position INTEGER PRIMARY KEY,
            path TEXT NOT NULL,
            is_folder INTEGER NOT NULL,
            added_at INTEGER NOT NULL);
        CREATE TABLE launches(
            item_id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            kind INTEGER NOT NULL,
            target TEXT NOT NULL,
            count INTEGER NOT NULL,
            last_launched INTEGER NOT NULL);
        """,
    ];

    private readonly Lock _gate = new();
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = paths.Database, DefaultTimeout = 5,
    }.ToString();
    private bool _ready, _disposed;

    /// <summary>A problem with the file or with what is in it, such as a value of the wrong type. Not a programming error.</summary>
    public static bool IsStorageFailure(Exception ex) => ex is SqliteException or IOException or UnauthorizedAccessException or ObjectDisposedException
        or InvalidCastException or ArgumentOutOfRangeException or OverflowException or FormatException;

    /// <summary>An open connection; the caller disposes it.</summary>
    public SqliteConnection Open()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_ready)
            {
                Prepare();
                _ready = true;
            }
        }
        return Connect();
    }

    private void Prepare()
    {
        Directory.CreateDirectory(paths.Root);
        try
        {
            Migrate();
        }
        catch (Exception ex) when (ex is UnusableDatabaseException or SqliteException { SqliteErrorCode: Corrupt or NotADatabase })
        {
            log.Error("storage", "The database cannot be used; setting it aside and starting a new one", ex);
            SetAside();
            Migrate();
        }
    }

    private void Migrate()
    {
        using var db = Connect();
        db.Execute("PRAGMA journal_mode=WAL");
        if (db.Scalar("PRAGMA quick_check(1)") as string is not "ok") throw new UnusableDatabaseException("integrity check failed");
        while (true)
        {
            // Read the version inside the write transaction: a second process may be migrating too.
            using var tx = db.BeginTransaction();
            var version = (long)db.Scalar("PRAGMA user_version")!;
            if (version > Migrations.Length) throw new UnusableDatabaseException($"schema version {version} is newer than this build");
            if (version == Migrations.Length) return;
            db.Execute(Migrations[version]);
            db.Execute($"PRAGMA user_version={version + 1}");
            tx.Commit();
        }
    }

    private SqliteConnection Connect()
    {
        var db = new SqliteConnection(_connectionString);
        try
        {
            db.Open();
            // Per-connection settings. secure_delete overwrites deleted content instead of only unlinking it.
            db.Execute("PRAGMA synchronous=NORMAL; PRAGMA secure_delete=ON");
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    /// <summary>Keeps one unusable copy for recovery; older ones are replaced so they do not outlive retention forever.</summary>
    private void SetAside()
    {
        ClearPool();
        foreach (var suffix in (string[])["", "-wal", "-shm"])
        {
            var target = paths.Database + ".unusable" + suffix;
            File.Delete(target);
            if (File.Exists(paths.Database + suffix)) File.Move(paths.Database + suffix, target);
        }
    }

    private void ClearPool()
    {
        using var db = new SqliteConnection(_connectionString);
        SqliteConnection.ClearPool(db);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        ClearPool();
    }

    private sealed class UnusableDatabaseException(string message) : Exception(message);
}

internal static class SqliteExtensions
{
    public static SqliteCommand Command(this SqliteConnection db, string sql, params ReadOnlySpan<(string Name, object? Value)> args)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in args) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    public static int Execute(this SqliteConnection db, string sql, params ReadOnlySpan<(string Name, object? Value)> args)
    {
        using var command = db.Command(sql, args);
        return command.ExecuteNonQuery();
    }

    public static object? Scalar(this SqliteConnection db, string sql, params ReadOnlySpan<(string Name, object? Value)> args)
    {
        using var command = db.Command(sql, args);
        return command.ExecuteScalar();
    }
}
