using Island.Core.Platform;
using Island.Core.Settings;
using Island.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Island.Windows.Tests.Shell;

/// <summary>Restored backups and some sync tools leave files read-only. Linux lets their owner replace them, Windows does not.</summary>
public sealed class ReadOnlyDataTests : IDisposable
{
    private readonly AppPaths _paths = new(Directory.CreateTempSubdirectory("island-").FullName);

    public void Dispose()
    {
        foreach (var file in Directory.GetFiles(_paths.Root)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_paths.Root, true);
    }

    [Fact]
    public void Settings_apply_for_this_run_and_the_file_stays_as_it_is()
    {
        File.WriteAllText(_paths.Settings, """{ "scale": 1.25 }""");
        File.SetAttributes(_paths.Settings, FileAttributes.ReadOnly);
        var store = new SettingsStore(_paths, NullLog.Instance);
        store.Update(s => s with { AutoHide = true });
        Assert.Equal((1.25, true, true), (store.Current.Scale, store.Current.AutoHide, store.LastSaveFailed));
        Assert.Equal("""{ "scale": 1.25 }""", File.ReadAllText(_paths.Settings));
        File.SetAttributes(_paths.Settings, FileAttributes.Normal);
        store.Update(s => s with { Scale = 1.5 });
        Assert.False(store.LastSaveFailed);
        Assert.Equal((1.5, true), (new SettingsStore(_paths, NullLog.Instance).Current.Scale, new SettingsStore(_paths, NullLog.Instance).Current.AutoHide));
    }

    private static object? Run(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    [Fact]
    public void A_database_can_still_be_read_and_is_not_replaced()
    {
        const string insert = "INSERT INTO meta VALUES('a', x'01')";
        using (var database = new IslandDatabase(_paths, NullLog.Instance))
        using (var db = database.Open()) Run(db, insert);
        File.SetAttributes(_paths.Database, FileAttributes.ReadOnly);
        using (var database = new IslandDatabase(_paths, NullLog.Instance))
        using (var db = database.Open())
        {
            Assert.Equal(1L, Run(db, "SELECT count(*) FROM meta"));
            Assert.Throws<SqliteException>(() => Run(db, "DELETE FROM meta"));
        }
        Assert.False(File.Exists(_paths.Database + ".unusable"));
        File.SetAttributes(_paths.Database, FileAttributes.Normal);
        using (var database = new IslandDatabase(_paths, NullLog.Instance))
        using (var db = database.Open()) Run(db, "DELETE FROM meta");
    }
}
