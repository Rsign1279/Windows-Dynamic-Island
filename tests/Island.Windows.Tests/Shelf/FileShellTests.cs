using System.Diagnostics;
using Island.Core.Clipboard;
using Island.Core.Platform;
using Island.Core.Settings;
using Island.Core.Shelf;
using Island.Core.Storage;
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
    public void Probe_never_throws()
    {
        var deep = Path.Combine(_folder, string.Join('\\', Enumerable.Repeat(new string('d', 60), 8)));
        Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(deep, "a.txt"), "abc");
        Assert.Equal(ShelfItemStatus.Available, _shell.Probe(Path.Combine(deep, "a.txt")).Status);
        foreach (var path in new[] { @"Q:\gone\x", @"C:\a|b", "C:\\" + new string('x', 40_000), @"C:\System Volume Information\x" })
            Assert.NotEqual(ShelfItemStatus.Available, _shell.Probe(path).Status);
    }

    /// <summary>An address that is reserved for documentation, so nothing answers there.</summary>
    [Fact]
    public async Task A_dead_network_share_does_not_hold_up_the_shelf()
    {
        var local = NewFile("local.txt");
        using var database = new IslandDatabase(new AppPaths(_folder), NullLog.Instance);
        using var shelf = new ShelfService(_shell, new Settings(), database, NullLog.Instance);
        var watch = Stopwatch.StartNew();
        await shelf.AddAsync([@"\\192.0.2.1\share\a", @"\\192.0.2.1\share\b", @"\\192.0.2.1\share\c", local]);
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(6));
        Assert.Equal("local.txt", Assert.Single(shelf.Items, i => i.Status == ShelfItemStatus.Available).Name);
    }

    private sealed class Settings : ISettingsService
    {
        public IslandSettings Current { get; } = new();
        public event Action<IslandSettings, IslandSettings>? Changed { add { } remove { } }
        public void Update(Func<IslandSettings, IslandSettings> change) => throw new NotSupportedException();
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
