using Island.Core.Clipboard;
using Island.Core.Platform;
using Island.Core.Shelf;
using Island.Windows.Clipboard;
using Island.Windows.Shelf;
using Windows.Graphics.Imaging;

namespace Island.Windows.Tests.Shelf;

public sealed class FileShellTests : IDisposable
{
    private readonly FileShell _shell = new(NullLog.Instance);
    private readonly string _folder = Directory.CreateTempSubdirectory("island-").FullName;

    public void Dispose()
    {
        // An Explorer window opened by the reveal test may still hold the folder.
        try { Directory.Delete(_folder, true); }
        catch (IOException) { }
    }

    private string NewFile(string name, byte[]? content = null)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, content ?? [1, 2, 3]);
        return path;
    }

    [Fact]
    public void Probe_reports_what_is_there()
    {
        Assert.Equal(new PathProbe(ShelfItemStatus.Available, false, 3), _shell.Probe(NewFile("a.txt")));
        Assert.Equal(new PathProbe(ShelfItemStatus.Available, true), _shell.Probe(_folder));
        Assert.Equal(ShelfItemStatus.Missing, _shell.Probe(Path.Combine(_folder, "gone.txt")).Status);
        var share = _shell.Probe(@"\\localhost\no-such-share\x");
        Assert.True(share.IsNetworkPath);
        Assert.NotEqual(ShelfItemStatus.Available, share.Status);
    }

    [Fact]
    public async Task Image_file_gives_a_picture()
    {
        var red = Enumerable.Repeat((byte[])[0, 0, 255, 255], 64 * 64).SelectMany(p => p).ToArray();
        var png = await _shell.GetImageAsync(NewFile("red.png", await ImageCodec.EncodePngAsync(red, 64, 64)), 64);
        Assert.NotNull(png);
        Assert.True(Png.TryMeasure(png, out var width, out var height, out _));
        Assert.InRange(width, 16, 64);
        Assert.InRange(height, 16, 64);
        var (pixels, _, _) = await ImageCodec.DecodeAsync(png, BitmapAlphaMode.Straight);
        Assert.Contains(pixels.Where((_, i) => i % 4 == 3), alpha => alpha == 255);
    }

    [Fact]
    public async Task Folders_and_plain_files_have_icons()
    {
        Assert.NotNull(await _shell.GetImageAsync(_folder, 48));
        Assert.NotNull(await _shell.GetImageAsync(NewFile("a.txt"), 48));
        Assert.Null(await _shell.GetImageAsync(Path.Combine(_folder, "gone.txt"), 48));
    }

    [Fact]
    public async Task Reveal_works_and_reports_missing_items()
    {
        Assert.Null(await _shell.RevealAsync(NewFile("reveal me.txt")));
        Assert.NotNull(await _shell.RevealAsync(Path.Combine(_folder, "gone.txt")));
        Assert.NotNull(await _shell.OpenAsync(Path.Combine(_folder, "gone.txt")));
    }

    [Fact]
    public void Code_needs_confirmation()
    {
        Assert.True(_shell.CanRunCode(@"C:\a\setup.exe"));
        Assert.True(_shell.CanRunCode(@"C:\a\tool"));
        Assert.True(_shell.CanRunCode(@"C:\a\run.bat"));
        Assert.False(_shell.CanRunCode(@"C:\a\photo.png"));
        Assert.False(_shell.CanRunCode(@"C:\a\notes.txt"));
    }
}
