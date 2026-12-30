namespace Island.Core.Shelf;

public enum ShelfItemStatus { Available, Missing, Inaccessible, Unchecked }

/// <summary>A reference to a file or folder. The shelf never copies, moves or deletes the original.</summary>
public sealed record ShelfItem(
    string Id, string Path, string Name, bool IsFolder, long? SizeBytes, bool IsNetworkPath, ShelfItemStatus Status, DateTimeOffset AddedAt);

public interface IShelfService
{
    IReadOnlyList<ShelfItem> Items { get; }
    event Action? Changed;
    /// <summary>Returns how many were added; duplicates and invalid paths are skipped.</summary>
    Task<int> AddAsync(IEnumerable<string> paths);
    void Remove(string id);
    void Clear();
    Task RefreshStatusAsync();
    /// <summary>Whether opening the item can run code, so the UI must confirm first.</summary>
    bool CanRunCode(ShelfItem item);
    /// <summary>Opens the original. Only call this for an explicit user action. Null on success, otherwise a message to show.</summary>
    Task<string?> OpenAsync(ShelfItem item);
    /// <summary>Shows the original in File Explorer. Null on success, otherwise a message to show.</summary>
    Task<string?> RevealAsync(ShelfItem item);
    /// <summary>PNG of the real thumbnail or icon, or null.</summary>
    Task<byte[]?> GetImageAsync(ShelfItem item, int size);
}
