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
}
