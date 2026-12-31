using Island.Core.Platform;
using Island.Core.Tests.Usage;

namespace Island.Core.Tests.Platform;

public sealed class AppPathsTests : IDisposable
{
    private readonly TempFolder _dir = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Deleting_data_leaves_nothing_of_ours_and_everything_else()
    {
        var root = Path.Combine(_dir.Path, "data");
        Directory.CreateDirectory(Path.Combine(root, "logs"));
        string[] ours = ["settings.json", "settings.json.tmp", "settings.corrupt-20260101000000000.json", "island.db", "island.db-wal", "island.db-shm",
            "usage-claude.json", "usage-alerts.json", Path.Combine("logs", "island.log"), Path.Combine("logs", "island.log.old"), Path.Combine("logs", "errors.log")];
        foreach (var f in ours) File.WriteAllText(Path.Combine(root, f), "");
        new AppPaths(root).DeleteData();
        Assert.False(Directory.Exists(root));

        Directory.CreateDirectory(Path.Combine(root, "logs"));
        string[] theirs = ["thesis.docx", "settings.ini", Path.Combine("logs", "other.log")];
        foreach (var f in ours.Concat(theirs)) File.WriteAllText(Path.Combine(root, f), "");
        new AppPaths(root).DeleteData();
        Assert.Equal(theirs.Order(), Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f)).Order());
    }
}
