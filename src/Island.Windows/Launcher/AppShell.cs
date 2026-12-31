using Island.Core.Launcher;
using Island.Core.Platform;
using Island.Windows.Shelf;

namespace Island.Windows.Launcher;

/// <summary>
/// The shell's own application list, <c>shell:AppsFolder</c>: the same entries as "All apps" in Start, for desktop and
/// packaged apps alike, each with an AppUserModelID that can be launched and has an icon.
/// </summary>
public sealed class AppShell(ILog log) : IAppShell
{
    private const string AppsFolder = @"shell:AppsFolder";
    private readonly ShellImages _images = new(log);
    private readonly BoundedCache<(string Id, int Size), Task<byte[]?>> _icons = new(256);

    public async Task<IReadOnlyList<InstalledApp>> GetAppsAsync()
    {
        var items = await new StaWorker("Island app list").RunAsync(() => ShellNative.ListFolder(AppsFolder)).ConfigureAwait(false);
        return [.. items.Where(i => i.Name.Length > 0 && i.ParsingName.Length > 0).Select(i => new InstalledApp(i.Name, i.ParsingName))];
    }

    public async Task<byte[]?> GetIconAsync(LaunchItem item, int size)
    {
        // Never contact a server just to draw an icon; the view has a generic folder glyph.
        if (item.Kind == LaunchKind.Website || (item.Kind is LaunchKind.Folder or LaunchKind.Executable && FileShell.IsNetwork(item.Target))) return null;
        var key = (item.Id, size);
        var icon = await _icons.GetOrAdd(key, _ => _images.GetPngAsync(ShellName(item), size, ShellNative.ImageFlags.IconOnly)).ConfigureAwait(false);
        if (icon is null) _icons.Remove(key); // try again next time
        return icon;
    }

    public async Task<string?> LaunchAsync(LaunchItem item)
    {
        try
        {
            return await new StaWorker("Island launch").RunAsync(() =>
            {
                if (item.Kind == LaunchKind.Executable && !File.Exists(item.Target)) return "The program has been moved or deleted.";
                if (item.Kind == LaunchKind.Folder && !Directory.Exists(item.Target)) return "The folder does not exist or cannot be reached.";
                var directory = item.Kind == LaunchKind.Executable ? Path.GetDirectoryName(item.Target) : null;
                return FileShell.Describe(ShellNative.Execute(ShellName(item), directory));
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log.Error("launcher", "Could not launch an item", ex);
            return "Windows reported an unexpected error.";
        }
    }

    private static string ShellName(LaunchItem item) =>
        item.Kind is LaunchKind.Win32App or LaunchKind.PackagedApp ? $@"{AppsFolder}\{item.Target}" : item.Target;
}
