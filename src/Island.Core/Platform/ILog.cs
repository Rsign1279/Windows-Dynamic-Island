namespace Island.Core.Platform;

/// <summary>
/// Diagnostic log. Never pass clipboard content, credentials, prompts, commands or file contents;
/// log counts, kinds, ids and error types instead.
/// </summary>
public interface ILog
{
    void Info(string area, string message);
    void Error(string area, string message, Exception? ex = null);
}

public sealed class NullLog : ILog
{
    public static readonly NullLog Instance = new();
    public void Info(string area, string message) { }
    public void Error(string area, string message, Exception? ex = null) { }
}

/// <summary>Folders Island writes to. Tests pass a temporary root.</summary>
public sealed record AppPaths(string Root)
{
    public string Settings => Path.Combine(Root, "settings.json");
    public string Database => Path.Combine(Root, "island.db");
    public string Logs => Path.Combine(Root, "logs");
    public static AppPaths Default { get; } = new(
        Environment.GetEnvironmentVariable("ISLAND_DATA_DIR") is { Length: > 0 } dir
            ? dir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Island"));

    /// <summary>Deletes what Island writes, and the folder only when nothing else is in it: ISLAND_DATA_DIR can name any folder.</summary>
    public void DeleteData()
    {
        foreach (var (folder, pattern) in new[] { (Logs, "island.log*"), (Logs, "errors.log"), (Root, "settings.*json*"), (Root, "island.db*"), (Root, "usage-*.json*") })
            if (Directory.Exists(folder))
                foreach (var file in Directory.GetFiles(folder, pattern)) File.Delete(file);
        foreach (var folder in new[] { Logs, Root })
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }
}
