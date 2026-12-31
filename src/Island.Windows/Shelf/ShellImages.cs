using Island.Core.Clipboard;
using Island.Core.Platform;
using Island.Windows.Clipboard;

namespace Island.Windows.Shelf;

/// <summary>Icons and thumbnails from the Windows shell as PNG.</summary>
internal sealed class ShellImages(ILog log)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private StaWorker _worker = new("Island shell images");

    public async Task<byte[]?> GetPngAsync(string parsingName, int size, ShellNative.ImageFlags flags)
    {
        var worker = _worker;
        try
        {
            var image = await worker.RunAsync(() => ShellNative.GetImage(parsingName, Math.Clamp(size, 16, 512), flags)).WaitAsync(Timeout).ConfigureAwait(false);
            if (image is not var (pixels, width, height)) return null;
            Dib.ToStraightAlpha(pixels);
            return await ImageCodec.EncodePngAsync(pixels, width, height).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Leave a stuck thumbnail handler behind instead of queueing every later image after it.
            Interlocked.CompareExchange(ref _worker, new StaWorker("Island shell images"), worker);
            log.Info("shell", "An image request timed out");
            return null;
        }
        catch (Exception ex)
        {
            log.Error("shell", "Could not read an image", ex);
            return null;
        }
    }
}
