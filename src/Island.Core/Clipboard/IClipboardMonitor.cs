namespace Island.Core.Clipboard;

/// <summary>Platform access to the system clipboard.</summary>
public interface IClipboardMonitor
{
    /// <summary>
    /// Asked with the source executable name (null if unknown) before any content is read. Return false to leave it unread.
    /// </summary>
    Func<string?, bool>? Accept { get; set; }
    /// <summary>Raised on a background thread.</summary>
    event Action<ClipContent>? Captured;
    void Start();
    void Stop();
    /// <summary>Writes the item. The monitor does not report its own writes.</summary>
    Task<bool> WriteAsync(ClipItem item);
}
