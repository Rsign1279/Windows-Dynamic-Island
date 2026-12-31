using Island.Core.Platform;
using Island.Core.Shelf;

namespace Island.Windows.Shelf;

/// <summary>File operations through the Windows shell.</summary>
public sealed class FileShell(ILog log) : IFileShell
{
    private readonly ShellImages _images = new(log);

    public PathProbe Probe(string path)
    {
        var network = IsNetwork(path);
        try
        {
            var folder = File.GetAttributes(path).HasFlag(FileAttributes.Directory);
            return new(ShelfItemStatus.Available, folder, folder ? null : new FileInfo(path).Length, network);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(ShelfItemStatus.Missing, IsNetworkPath: network);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return new(ShelfItemStatus.Inaccessible, IsNetworkPath: network);
        }
    }

    /// <summary>UNC or a mapped drive. Does not contact the server.</summary>
    internal static bool IsNetwork(string path) =>
        WindowsPath.IsUnc(path) || (path.Length >= 3 && new DriveInfo(path[..3]).DriveType == DriveType.Network);

    /// <summary>
    /// Files without an extension count too: for "C:\a\tool" the shell may start "tool.exe" from the same folder.
    /// </summary>
    public bool CanRunCode(string path) =>
        WindowsPath.Extension(path) is not { Length: > 0 } extension || RiskyFileTypes.Contains(path) || ShellNative.AssocIsDangerous(extension);

    public Task<string?> OpenAsync(string path) => ActAsync(path, "open", () =>
    {
        var directory = Path.GetDirectoryName(path);
        var error = ShellNative.Execute(path, directory);
        if (error == ShellNative.ErrorNoAssociation) error = ShellNative.Execute(path, directory, "openas"); // "How do you want to open this?"
        return Describe(error);
    });

    public Task<string?> RevealAsync(string path) => ActAsync(path, "reveal", () =>
        ShellNative.Reveal(path) == 0 ? null : "File Explorer could not show this item.");

    public Task<byte[]?> GetImageAsync(string path, int size) => _images.GetPngAsync(path, size, ShellNative.ImageFlags.Default);

    /// <summary>A thread of its own per action, because a security prompt keeps it busy until the user answers.</summary>
    private async Task<string?> ActAsync(string path, string operation, Func<string?> action)
    {
        try
        {
            return await new StaWorker("Island shell").RunAsync(() => Path.Exists(path) ? action() : Describe(ShellNative.ErrorFileNotFound)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log.Error("shelf", $"Could not {operation} an item", ex);
            return "Windows reported an unexpected error.";
        }
    }

    /// <summary>Null when there is nothing to tell the user.</summary>
    internal static string? Describe(int error) => error switch
    {
        0 or ShellNative.ErrorCancelled => null,
        ShellNative.ErrorFileNotFound or ShellNative.ErrorPathNotFound => "It has been moved or deleted.",
        ShellNative.ErrorAccessDenied => "Windows denied access.",
        ShellNative.ErrorNoAssociation => "No app is set up to open this type of file.",
        _ => $"Windows could not open it (error {error}).",
    };
}
