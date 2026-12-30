namespace Island.Core.Clipboard;

public enum ClipKind { Text, Url, Image, Files }

/// <param name="Preview">Short, single-line text that is safe to show.</param>
/// <param name="Text">Full text for Text and Url; newline-separated paths for Files; null for Image.</param>
/// <param name="ImagePng">PNG bytes for Image, loaded on demand (null in list results).</param>
public sealed record ClipItem(
    long Id, ClipKind Kind, string Preview, string? Text, byte[]? ImagePng, string ContentHash,
    DateTimeOffset CopiedAt, bool Pinned, string? SourceApp);

public interface IClipboardService
{
    bool IsPaused { get; set; }
    event Action? Changed;
    IReadOnlyList<ClipItem> Search(string? query, int limit = 100);
    ClipItem? Load(long id);
    /// <summary>Puts the item back on the Windows clipboard.</summary>
    Task<bool> CopyAsync(long id);
    void SetPinned(long id, bool pinned);
    void Delete(long id);
    /// <summary>Deletes everything except pinned items unless <paramref name="includePinned"/>.</summary>
    void Clear(bool includePinned);
}
