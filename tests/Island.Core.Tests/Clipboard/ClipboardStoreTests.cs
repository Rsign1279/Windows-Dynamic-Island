using System.Text;
using Island.Core.Clipboard;
using Island.Core.Platform;
using Island.Core.Storage;

namespace Island.Core.Tests.Clipboard;

public sealed class ClipboardStoreTests : IDisposable
{
    private static readonly ClipRetention Keep = new(100, TimeSpan.FromDays(7));
    private readonly TempDatabase _temp = new();
    private readonly TestProtector _protector = new();
    private readonly TestClock _clock = new();
    private ClipboardStore _store;

    public ClipboardStoreTests() => _store = NewStore();
    public void Dispose() => _temp.Dispose();

    private ClipboardStore NewStore() => new(_temp.Database, _protector, NullLog.Instance, _clock);
    private void Restart()
    {
        _temp.Reopen();
        _store = NewStore();
    }
    private void Add(string text, string? app = null, ClipRetention? retention = null)
    {
        _clock.Advance(TimeSpan.FromSeconds(1));
        _store.Add(ClipContent.FromText(text, app), retention ?? Keep);
    }
    private string[] Texts(string? query = null) => _store.Search(query).Select(i => i.Text!).ToArray();

    /// <summary>A structurally valid header with the given size; pixel data is irrelevant to the store.</summary>
    internal static byte[] FakePng(int width, int height, int padding = 0)
    {
        byte[] Int(int v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Int(13), .. "IHDR"u8, .. Int(width), .. Int(height), 8, 6, 0, 0, 0, .. Int(0),
            .. Int(0), .. "IEND"u8, .. Int(0), .. new byte[padding]];
    }

    [Fact]
    public void Newest_first_and_survives_restart()
    {
        Add("one", "notepad.exe");
        Add("two");
        Restart();
        Assert.Equal(["two", "one"], Texts());
        Assert.Equal("notepad.exe", _store.Search("one")[0].SourceApp);
    }

    [Fact]
    public void Duplicate_moves_to_top_and_keeps_pin_even_after_restart()
    {
        Add("one");
        _store.SetPinned(_store.Search("one")[0].Id, true);
        Add("two");
        Restart();
        Add("one");
        var items = _store.Search(null);
        Assert.Equal(2, items.Count);
        Assert.Equal("one", items[0].Text);
        Assert.True(items[0].Pinned);
        Assert.True(items[0].CopiedAt > items[1].CopiedAt);
    }

    [Theory]
    [InlineData("100%", "100% sure")]
    [InlineData("a_b", "a_b literal")]
    [InlineData("'; DROP TABLE clips;--", "x '; DROP TABLE clips;-- y")]
    [InlineData("SURE 100", "100% sure")]
    public void Search_is_literal_and_case_insensitive(string query, string expected)
    {
        Add("100% sure");
        Add("100 percent");
        Add("a_b literal");
        Add("aXb other");
        Add("x '; DROP TABLE clips;-- y");
        Assert.Equal([expected], Texts(query));
    }

    [Fact]
    public void Retention_evicts_oldest_but_never_pinned()
    {
        Add("pinned");
        _store.SetPinned(_store.Search(null)[0].Id, true);
        for (var i = 0; i < 5; i++) Add("item " + i, retention: new(3, TimeSpan.FromDays(7)));
        Assert.Equal(["pinned", "item 4", "item 3", "item 2"], Texts());

        _clock.Advance(TimeSpan.FromDays(8));
        Assert.True(_store.Prune(Keep));
        Assert.False(_store.Prune(Keep));
        Restart();
        Assert.Equal(["pinned"], Texts());
    }

    [Fact]
    public void Image_budget_bounds_disk_use()
    {
        var size = ClipContent.MaxImageBytes - 100;
        for (var i = 1; i <= 7; i++) _store.Add(ClipContent.FromImage(FakePng(i, 1, size), null), Keep);
        Assert.InRange(_store.Search(null).Count, 5, 6);
        Assert.Equal("Image 7 × 1", _store.Search(null)[0].Preview);
    }

    [Fact]
    public void Images_are_listed_without_bytes_and_loaded_on_demand()
    {
        var png = FakePng(640, 480);
        _store.Add(ClipContent.FromImage(png, null), Keep);
        Restart();
        var item = Assert.Single(_store.Search("image"));
        Assert.Null(item.ImagePng);
        Assert.Equal("Image 640 × 480", item.Preview);
        Assert.Equal(png, _store.Load(item.Id)!.ImagePng);
    }

    [Fact]
    public void Nothing_readable_reaches_the_disk()
    {
        Add("correct horse battery staple", "app.exe");
        Add("https://example.com/private-path");
        _store.Add(ClipContent.FromFiles([@"C:\Users\me\secret-plan.docx"], null), Keep);
        _temp.Database.Dispose();
        foreach (var file in Directory.GetFiles(_temp.Paths.Root))
        {
            var bytes = File.ReadAllBytes(file);
            foreach (var secret in (string[])["battery", "private-path", "secret-plan"])
            {
                Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(secret)));
                Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(secret)));
            }
        }
    }

    [Fact]
    public void Clear_keeps_pinned_unless_asked_and_removes_ciphertext()
    {
        Add("keep");
        _store.SetPinned(_store.Search(null)[0].Id, true);
        Add("drop");
        byte[] Cipher(long id)
        {
            using var db = _temp.Database.Open();
            return (byte[])db.Scalar("SELECT payload FROM clips WHERE id=$id", ("$id", id))!;
        }
        var cipher = Cipher(_store.Search("drop")[0].Id);
        _store.Clear(false);
        Assert.Equal(["keep"], Texts());
        _temp.Database.Dispose();
        foreach (var file in Directory.GetFiles(_temp.Paths.Root)) Assert.Equal(-1, File.ReadAllBytes(file).AsSpan().IndexOf(cipher));
        Restart();
        _store.Clear(true);
        Assert.Empty(Texts());
    }

    [Fact]
    public void Lost_encryption_key_hides_items_and_new_ones_still_work()
    {
        Add("old");
        _protector.Key = new byte[32];
        Restart();
        Assert.Empty(Texts());
        Add("new");
        Add("old");
        Restart();
        Assert.Equal(["old", "new"], Texts());
    }

    [Fact]
    public void Unknown_ids_are_harmless()
    {
        Assert.Null(_store.Load(42));
        _store.Touch(42);
        _store.Delete(42);
        _store.SetPinned(42, true);
        Assert.Empty(Texts());
    }

    [Fact]
    public async Task Concurrent_adds_searches_and_deletes()
    {
        await Task.WhenAll(Enumerable.Range(0, 60).Select(i => Task.Run(() =>
        {
            _store.Add(ClipContent.FromText("text " + i % 30, null), Keep);
            _store.Search("text");
            if (i % 10 == 0) _store.Delete(_store.Search(null)[0].Id);
        })));
        var before = _store.Search(null).Select(i => i.Id).Order().ToArray();
        Restart();
        Assert.Equal(before, _store.Search(null).Select(i => i.Id).Order());
    }

    [Fact]
    public void Previews_are_single_line_and_bounded()
    {
        Add("  first\r\n\tsecond\u202Egnp.exe " + new string('x', 5000));
        var preview = _store.Search(null)[0].Preview;
        Assert.StartsWith("first secondgnp.exe x", preview);
        Assert.InRange(preview.Length, 100, 160);
        _store.Add(ClipContent.FromFiles([@"C:\a\one.txt", @"C:\a\two.txt", @"C:\a\three.txt"], null), Keep);
        Assert.Equal("one.txt and 2 more", _store.Search(null)[0].Preview);
    }
}

public class ClipContentTests
{
    [Theory]
    [InlineData("https://example.com/a?b=c", true)]
    [InlineData("  http://example.com \r\n", true)]
    [InlineData("https://", false)]
    [InlineData("https://a.com https://b.com", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///C:/x", false)]
    [InlineData("example.com", false)]
    public void Url_detection(string text, bool expected) => Assert.Equal(expected, ClipContent.IsUrl(text));

    [Fact]
    public void Png_measure_ignores_trailing_padding_and_rejects_bombs()
    {
        var exact = ClipboardStoreTests.FakePng(10, 20);
        Assert.True(Png.TryMeasure(ClipboardStoreTests.FakePng(10, 20, padding: 9), out var w, out var h, out var length));
        Assert.Equal((10, 20, exact.Length), (w, h, length));
        Assert.False(Png.TryMeasure(ClipboardStoreTests.FakePng(100_000, 100_000), out _, out _, out _));
        Assert.False(Png.TryMeasure(ClipboardStoreTests.FakePng(-1, 5), out _, out _, out _));
        Assert.False(Png.TryMeasure(exact.AsSpan(0, exact.Length - 2), out _, out _, out _));
        Assert.False(Png.TryMeasure([], out _, out _, out _));
        exact[33] = 0xFF; // chunk length far beyond the data
        Assert.False(Png.TryMeasure(exact, out _, out _, out _));
    }

    [Theory]
    [InlineData("a😀b", 3, "a…")]
    [InlineData("😀😀", 2, "…")]
    [InlineData("abc", 3, "abc")]
    [InlineData(" \u0000\u200B ", 9, "")]
    public void Clean_never_splits_a_character(string text, int max, string expected) => Assert.Equal(expected, DisplayText.Clean(text, max));
}
