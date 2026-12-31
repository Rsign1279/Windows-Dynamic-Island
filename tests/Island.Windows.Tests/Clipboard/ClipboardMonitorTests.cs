using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Island.Core.Clipboard;
using Island.Core.Platform;
using Island.Core.Settings;
using Island.Core.Storage;
using Island.Windows.Clipboard;
using Windows.Graphics.Imaging;

namespace Island.Windows.Tests.Clipboard;

/// <summary>Uses the real clipboard of the desktop session. A second monitor plays the other program.</summary>
public sealed class ClipboardMonitorTests : IDisposable
{
    private readonly ClipboardMonitor _reader = new(NullLog.Instance), _other = new(NullLog.Instance);
    private readonly ConcurrentQueue<ClipContent> _captured = new();

    public ClipboardMonitorTests()
    {
        _reader.Accept = _ => true;
        _reader.Captured += _captured.Enqueue;
        _reader.Start();
        Settle(_reader).GetAwaiter().GetResult();
    }

    /// <summary>Start and Stop are queued. An empty write goes through the same queue, so afterwards they have taken effect.</summary>
    private static Task Settle(ClipboardMonitor monitor) => monitor.WriteFormatsAsync([]);

    public void Dispose()
    {
        _reader.Dispose();
        _other.Dispose();
    }

    private static ClipItem Item(ClipKind kind, string? text, byte[]? png = null) => new(1, kind, "", text, png, "", DateTimeOffset.Now, false, null);
    private static (uint, byte[]) Text(string text) => (ClipboardNative.CF_UNICODETEXT, Encoding.Unicode.GetBytes(text + '\0'));
    private async Task Copy(params (uint, byte[])[] formats) => Assert.True(await _other.WriteFormatsAsync(formats));

    private async Task<ClipContent> Next(Func<ClipContent, bool>? match = null)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            while (_captured.TryDequeue(out var content))
                if (match is null || match(content)) return content;
            await Task.Delay(20);
        }
        throw new TimeoutException("No clipboard change was captured");
    }

    [Theory]
    [InlineData("Grüße 你好 😀\r\nline two", ClipKind.Text)]
    [InlineData("https://example.com/path?q=1", ClipKind.Url)]
    public async Task Text_round_trip(string text, ClipKind kind)
    {
        Assert.True(await _other.WriteAsync(Item(kind, text)));
        var content = await Next();
        Assert.Equal(kind, content.Kind);
        Assert.Equal(text, content.Text);
        Assert.Equal(Path.GetFileName(Environment.ProcessPath), content.SourceApp);
    }

    [Fact]
    public async Task Image_round_trip_keeps_transparency()
    {
        byte[] pixels = [0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 255, 0, 0, 0, 0];
        var png = await ImageCodec.EncodePngAsync(pixels, 2, 2);
        Assert.True(await _other.WriteAsync(Item(ClipKind.Image, null, png)));
        var content = await Next();
        Assert.Equal(ClipKind.Image, content.Kind);
        var (decoded, width, height) = await ImageCodec.DecodeAsync(content.ImagePng!, BitmapAlphaMode.Straight);
        Assert.Equal((2, 2), (width, height));
        Assert.Equal(pixels, decoded);
    }

    [Fact]
    public async Task Bitmap_without_png_is_converted()
    {
        byte[] pixels = [0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 255, 9, 8, 7, 255];
        await Copy((ClipboardNative.CF_DIB, Dib.FromPremultipliedBgra(pixels, 2, 2)));
        var (decoded, _, _) = await ImageCodec.DecodeAsync((await Next()).ImagePng!, BitmapAlphaMode.Straight);
        Assert.Equal(pixels, decoded);
    }

    [Fact]
    public async Task Files_round_trip()
    {
        const string Paths = "C:\\Windows\\notepad.exe\nC:\\Users\\Ünï çode.txt";
        Assert.True(await _other.WriteAsync(Item(ClipKind.Files, Paths)));
        var content = await Next();
        Assert.Equal((ClipKind.Files, Paths), (content.Kind, content.Text));
    }

    [Fact]
    public async Task Opt_out_formats_are_honored()
    {
        await Copy(Text("excluded"), (ClipboardMonitor.ExcludeFromMonitors, [0]));
        await Task.Delay(300);
        await Copy(Text("no history"), (ClipboardMonitor.CanIncludeInHistory, [0, 0, 0, 0]));
        await Task.Delay(300);
        await Copy(Text("viewer ignore"), (ClipboardMonitor.ViewerIgnore, [0]));
        await Task.Delay(300);
        await Copy(Text("allowed"), (ClipboardMonitor.CanIncludeInHistory, [1, 0, 0, 0]));
        Assert.Equal("allowed", (await Next()).Text);
        // Only restricts syncing to other devices.
        await Copy(Text("local"), (ClipboardNative.RegisterClipboardFormat("CanUploadToCloudClipboard"), [0, 0, 0, 0]));
        Assert.Equal("local", (await Next()).Text);
    }

    [Fact]
    public async Task Rejected_source_and_own_writes_are_not_reported()
    {
        string? asked = null;
        _reader.Accept = app => { asked = app; return false; };
        await Copy(Text("rejected"));
        await Task.Delay(400);
        Assert.Equal(Path.GetFileName(Environment.ProcessPath), asked);

        _reader.Accept = _ => true;
        Assert.True(await _reader.WriteAsync(Item(ClipKind.Text, "own")));
        await Task.Delay(400);
        await Copy(Text("after"));
        Assert.Equal("after", (await Next()).Text);
    }

    [Fact]
    public async Task Stop_and_start()
    {
        _reader.Stop();
        await Settle(_reader);
        await Copy(Text("while stopped"));
        await Task.Delay(400);
        _reader.Start();
        await Settle(_reader);
        await Copy(Text("while running"));
        Assert.Equal("while running", (await Next()).Text);
    }

    [Fact]
    public async Task Bursts_are_coalesced_to_the_final_content()
    {
        for (var i = 0; i < 20; i++) await Copy(Text("burst " + i));
        await Task.Delay(1000);
        Assert.InRange(_captured.Count, 1, 19);
        Assert.Equal("burst 19", _captured.Last().Text);
    }

    [Fact]
    public async Task Waits_for_a_locked_clipboard()
    {
        await Copy(Text("behind a lock"));
        await Task.Run(() =>
        {
            for (var i = 0; !ClipboardNative.OpenClipboard(0); i++)
            {
                Assert.True(i < 200, "The test could not lock the clipboard");
                Thread.Sleep(5);
            }
            Thread.Sleep(1200);
            ClipboardNative.CloseClipboard();
        });
        Assert.Equal("behind a lock", (await Next()).Text);
    }

    [Fact]
    public async Task A_huge_item_is_skipped_and_the_next_one_is_not()
    {
        await Copy(Text(new string('x', 20_000_000)));
        await Task.Delay(500);
        await Copy(Text("small again"));
        Assert.Equal("small again", (await Next()).Text);
    }

    [Fact]
    public async Task Works_again_after_a_program_held_the_clipboard_too_long()
    {
        await Copy(Text("lost behind the lock"));
        await Task.Run(() =>
        {
            for (var i = 0; !ClipboardNative.OpenClipboard(0); i++)
            {
                Assert.True(i < 200, "The test could not lock the clipboard");
                Thread.Sleep(5);
            }
            Thread.Sleep(9000); // longer than all retries together
            ClipboardNative.CloseClipboard();
        });
        _captured.Clear();
        await Copy(Text("after the lock"));
        Assert.Equal("after the lock", (await Next()).Text);
    }

    [Fact]
    public async Task Service_records_encrypts_and_copies_back()
    {
        var root = Path.Combine(Path.GetTempPath(), "island-" + Guid.NewGuid().ToString("N"));
        using var database = new IslandDatabase(new AppPaths(root), NullLog.Instance);
        try
        {
            using var monitor = new ClipboardMonitor(NullLog.Instance);
            using var service = new ClipboardService(new ClipboardStore(database, new DpapiProtector(), NullLog.Instance), monitor, new Settings(), NullLog.Instance);
            await Settle(monitor);
            await Copy(Text("integration marker"));
            var watch = Stopwatch.StartNew();
            while (service.Search("integration").Count == 0 && watch.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(20);
            var item = Assert.Single(service.Search("integration"));

            await Copy(Text("something else"));
            _captured.Clear();
            Assert.True(await service.CopyAsync(item.Id));
            Assert.Equal("integration marker", (await Next(c => c.Text != "something else")).Text);
        }
        finally
        {
            database.Dispose();
            Directory.Delete(root, true);
        }
    }

    private sealed class Settings : ISettingsService
    {
        public IslandSettings Current { get; } = new();
        public event Action<IslandSettings, IslandSettings>? Changed { add { } remove { } }
        public void Update(Func<IslandSettings, IslandSettings> change) => throw new NotSupportedException();
    }
}
