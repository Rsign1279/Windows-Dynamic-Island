namespace Island.Core.Shelf;

/// <summary>What is known about a path right now.</summary>
public sealed record PathProbe(ShelfItemStatus Status, bool IsFolder = false, long? SizeBytes = null, bool IsNetworkPath = false);

/// <summary>File operations of the platform shell. None of them copies, moves or deletes anything.</summary>
public interface IFileShell
{
    /// <summary>Synchronous and may block for a long time on a dead network share.</summary>
    PathProbe Probe(string path);
    /// <summary>Whether opening the file can run code.</summary>
    bool CanRunCode(string path);
    /// <summary>Null on success, otherwise a message to show.</summary>
    Task<string?> OpenAsync(string path);
    /// <summary>Selects the item in the file manager. Null on success, otherwise a message to show.</summary>
    Task<string?> RevealAsync(string path);
    /// <summary>PNG of the thumbnail or icon, or null.</summary>
    Task<byte[]?> GetImageAsync(string path, int size);
}
