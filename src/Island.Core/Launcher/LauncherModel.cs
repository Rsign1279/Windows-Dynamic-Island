namespace Island.Core.Launcher;

public enum LaunchKind { Win32App, PackagedApp, Executable, Folder, Website }

/// <param name="Target">Shortcut path, AppUserModelID, executable, folder or https URL, depending on Kind.</param>
public sealed record LaunchItem(string Id, string Name, LaunchKind Kind, string Target, bool Pinned = false, int LaunchCount = 0, DateTimeOffset? LastLaunched = null);

public interface ILauncherService
{
    IReadOnlyList<LaunchItem> Pinned { get; }
    IReadOnlyList<LaunchItem> Recent { get; }
    event Action? Changed;
    Task RefreshAsync();
    IReadOnlyList<LaunchItem> Search(string query, int limit = 12);
    /// <summary>PNG bytes of the item's real shell icon, or null.</summary>
    Task<byte[]?> GetIconAsync(LaunchItem item, int size);
    /// <summary>Null on success, otherwise a message to show.</summary>
    Task<string?> LaunchAsync(LaunchItem item);
    void SetPinned(LaunchItem item, bool pinned);
    /// <summary>Null on success, otherwise why the shortcut was rejected.</summary>
    string? AddCustom(string name, LaunchKind kind, string target);
    void RemoveCustom(string id);
}
