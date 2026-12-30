namespace Island.Core.Launcher;

/// <summary>An entry of the system's application list.</summary>
/// <param name="AppId">AppUserModelID.</param>
public sealed record InstalledApp(string Name, string AppId);

/// <summary>Platform side of the launcher.</summary>
public interface IAppShell
{
    Task<IReadOnlyList<InstalledApp>> GetAppsAsync();
    /// <summary>PNG bytes or null.</summary>
    Task<byte[]?> GetIconAsync(LaunchItem item, int size);
    /// <summary>The item has been validated. Null on success, otherwise a message to show.</summary>
    Task<string?> LaunchAsync(LaunchItem item);
}
