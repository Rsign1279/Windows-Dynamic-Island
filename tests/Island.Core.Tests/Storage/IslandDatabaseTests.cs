using Island.Core.Platform;
using Island.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Island.Core.Tests.Storage;

public class IslandDatabaseTests
{
    [Fact]
    public void New_database_uses_wal_and_secure_delete()
    {
        using var temp = new TempDatabase();
        using var db = temp.Database.Open();
        Assert.Equal("wal", db.Scalar("PRAGMA journal_mode"));
        Assert.Equal(1L, db.Scalar("PRAGMA secure_delete"));
        Assert.Equal(1L, db.Scalar("PRAGMA user_version"));
    }

    [Fact]
    public void Reopening_keeps_data()
    {
        using var temp = new TempDatabase();
        using (var db = temp.Database.Open()) db.Execute("INSERT INTO meta VALUES('a', x'01')");
        temp.Reopen();
        using var again = temp.Database.Open();
        Assert.Equal(1L, again.Scalar("SELECT count(*) FROM meta"));
    }

    [Fact]
    public void Garbage_file_is_set_aside_and_replaced()
    {
        using var temp = new TempDatabase();
        Directory.CreateDirectory(temp.Paths.Root);
        File.WriteAllText(temp.Paths.Database, new string('x', 5000));
        using var db = temp.Database.Open();
        Assert.Equal(0L, db.Scalar("SELECT count(*) FROM clips"));
        Assert.StartsWith("xxx", File.ReadAllText(temp.Paths.Database + ".unusable"));
    }

    [Fact]
    public void Damaged_pages_are_detected()
    {
        using var temp = new TempDatabase();
        using (var db = temp.Database.Open())
        {
            for (var i = 0; i < 200; i++) db.Execute("INSERT INTO meta VALUES($k, zeroblob(500))", ("$k", "k" + i));
            db.Execute("PRAGMA wal_checkpoint(TRUNCATE)");
        }
        temp.Database.Dispose();
        using (var file = File.OpenWrite(temp.Paths.Database))
        {
            file.Position = 4096;
            file.Write(Enumerable.Repeat((byte)0xAB, (int)file.Length - 4096).ToArray());
        }
        temp.Reopen();
        using var again = temp.Database.Open();
        Assert.Equal(0L, again.Scalar("SELECT count(*) FROM meta"));
        Assert.True(File.Exists(temp.Paths.Database + ".unusable"));
    }

    [Fact]
    public void Database_from_a_newer_version_is_preserved_not_modified()
    {
        using var temp = new TempDatabase();
        using (var db = temp.Database.Open()) db.Execute("PRAGMA user_version=99");
        temp.Reopen();
        using (var db = temp.Database.Open()) Assert.Equal(1L, db.Scalar("PRAGMA user_version"));
        using var old = new SqliteConnection($"Data Source={temp.Paths.Database}.unusable;Pooling=False");
        old.Open();
        Assert.Equal(99L, old.Scalar("PRAGMA user_version"));
    }

    [Fact]
    public async Task Concurrent_writers_from_two_instances_all_succeed()
    {
        using var temp = new TempDatabase();
        using var second = new IslandDatabase(temp.Paths, NullLog.Instance);
        await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(() =>
        {
            using var db = (i % 2 == 0 ? temp.Database : second).Open();
            db.Execute("INSERT INTO meta VALUES($k, x'00')", ("$k", "k" + i));
        })));
        using var check = temp.Database.Open();
        Assert.Equal(200L, check.Scalar("SELECT count(*) FROM meta"));
    }

    /// <summary>Another process, such as a backup, holds the file. It is healthy, so it must not be set aside.</summary>
    [Fact]
    public void A_locked_database_is_used_again_once_it_is_free()
    {
        using var temp = new TempDatabase();
        using (var db = temp.Database.Open()) db.Execute("INSERT INTO launches VALUES('app:x', 'X', 1, 'x', 1, 0)");
        temp.Reopen();
        using (var other = new SqliteConnection($"Data Source={temp.Paths.Database};Pooling=False"))
        {
            other.Open();
            other.Execute("PRAGMA locking_mode=EXCLUSIVE; BEGIN EXCLUSIVE; UPDATE launches SET count=2; COMMIT");
            Assert.Throws<SqliteException>(() => temp.Database.Open().Dispose());
        }
        using (var db = temp.Database.Open()) Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM launches"));
        Assert.False(File.Exists(temp.Paths.Database + ".unusable"));
    }
}
