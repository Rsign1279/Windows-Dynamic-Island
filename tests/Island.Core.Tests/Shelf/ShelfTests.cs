using System.Collections.Concurrent;
using System.Diagnostics;
using Island.Core.Platform;
using Island.Core.Settings;
using Island.Core.Shelf;

namespace Island.Core.Tests.Shelf;

public class WindowsPathTests
{
    [Theory]
    [InlineData(@"c:\a\b.txt", @"C:\a\b.txt")]
    [InlineData(@"C:/a//b\", @"C:\a\b")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData(@"\\srv\share\x", @"\\srv\share\x")]
    [InlineData(@"\\srv\share\", @"\\srv\share")]
    public void Accepts(string input, string expected)
    {
        Assert.True(WindowsPath.TryNormalize(input, out var path));
        Assert.Equal(expected, path);
    }

    [Theory]
    [InlineData(null), InlineData(""), InlineData("a.txt"), InlineData(@"\a"), InlineData("C:"), InlineData("C:a")]
    [InlineData(@"C:\a\..\b"), InlineData(@"C:\.\b"), InlineData(@"\\?\C:\a"), InlineData(@"\\.\pipe\x"), InlineData(@"\\srv")]
    [InlineData(@"C:\a.txt:stream"), InlineData("C:\\a\"b"), InlineData(@"C:\*.txt"), InlineData("C:\\a\nb"), InlineData("https://a.b/c")]
    [InlineData("shell:AppsFolder")]
    public void Rejects(string? input) => Assert.False(WindowsPath.TryNormalize(input, out _));

    [Theory]
    [InlineData(@"C:\a\setup.EXE", true), InlineData(@"C:\a\setup.exe. ", true), InlineData(@"C:\a\invoice.pdf.js", true)]
    [InlineData(@"C:\a\x.lnk", true), InlineData(@"C:\a\photo.png", false), InlineData(@"C:\a.exe\readme", false), InlineData(@"C:\a\x.wsb", true)]
    public void Risky_types(string path, bool risky) => Assert.Equal(risky, RiskyFileTypes.Contains(path));
}

public sealed class ShelfServiceTests : IDisposable
{
    private sealed class FakeShell : IFileShell
    {
        public ConcurrentDictionary<string, PathProbe> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ManualResetEventSlim Network { get; } = new(true);
        public int Calls;
        public PathProbe Probe(string path)
        {
            Interlocked.Increment(ref Calls);
            if (WindowsPath.IsUnc(path)) Network.Wait();
            return Files.GetValueOrDefault(path) ?? new(ShelfItemStatus.Missing);
        }
        public bool CanRunCode(string path) => RiskyFileTypes.Contains(path);
        public Task<string?> OpenAsync(string path) => Task.FromResult<string?>(null);
        public Task<string?> RevealAsync(string path) => Task.FromResult<string?>(null);
        public Task<byte[]?> GetImageAsync(string path, int size) => Task.FromResult<byte[]?>([1]);
        public void Add(params string[] paths)
        {
            foreach (var p in paths) Files[p] = new(ShelfItemStatus.Available, false, 5, WindowsPath.IsUnc(p));
        }
    }

    private readonly TempDatabase _temp = new();
    private readonly FakeShell _shell = new();
    private readonly TestSettings _settings = new();
    private readonly List<ShelfService> _services = [];

    /// <param name="probeTimeout">Generous unless a test is about it, because a busy computer delays even a fake probe.</param>
    private ShelfService NewService(int probeTimeout = 10_000)
    {
        var service = new ShelfService(_shell, _settings, _temp.Database, NullLog.Instance, probeTimeout: TimeSpan.FromMilliseconds(probeTimeout));
        _services.Add(service);
        return service;
    }

    public void Dispose()
    {
        _shell.Network.Set();
        foreach (var service in _services) service.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Adds_valid_new_paths_once()
    {
        _shell.Add(@"C:\a.txt", @"C:\b.txt");
        var shelf = NewService();
        Assert.Equal(2, await shelf.AddAsync([@"C:\a.txt", @"c:\A.TXT", "junk", @"C:\missing.txt", @"C:/b.txt"]));
        Assert.Equal(0, await shelf.AddAsync([@"C:\A.txt"]));
        Assert.Equal(["a.txt", "b.txt"], shelf.Items.Select(i => i.Name));
        shelf.Remove(shelf.Items[0].Id);
        Assert.Equal("b.txt", Assert.Single(shelf.Items).Name);
    }

    [Fact]
    public async Task No_icon_is_fetched_for_files_that_can_name_a_remote_one()
    {
        _shell.Add(@"C:\a.png", @"C:\a.lnk", @"C:\a.URL", @"C:\a.scf", @"C:\a.library-ms");
        var shelf = NewService();
        Assert.Equal(5, await shelf.AddAsync([.. _shell.Files.Keys]));
        foreach (var item in shelf.Items) Assert.Equal(item.Name == "a.png", await shelf.GetImageAsync(item, 32) is not null);
    }

    [Fact]
    public async Task A_folder_that_may_have_become_a_program_asks_first()
    {
        _shell.Files[@"C:\docs"] = _shell.Files[@"C:\x.exe"] = new(ShelfItemStatus.Available, true, null, false);
        var shelf = NewService();
        await shelf.AddAsync([@"C:\docs", @"C:\x.exe"]);
        Assert.Equal([false, true], shelf.Items.Select(shelf.CanRunCode));
    }

    [Fact]
    public async Task Is_bounded()
    {
        var paths = Enumerable.Range(0, 150).Select(i => $@"C:\{i}").ToArray();
        _shell.Add(paths);
        var shelf = NewService();
        Assert.Equal(ShelfService.MaxItems, await shelf.AddAsync(paths));
        Assert.Equal(0, await shelf.AddAsync([@"C:\149"]));
    }

    [Fact]
    public async Task Dead_share_times_out_once_and_does_not_pile_up_probes()
    {
        var remote = Enumerable.Range(0, 20).Select(i => $@"\\nas\data\{i}").ToArray();
        _shell.Add([.. remote, @"C:\local"]);
        _shell.Network.Reset();
        var shelf = NewService(probeTimeout: 100);
        var watch = Stopwatch.StartNew();
        Assert.Equal(21, await shelf.AddAsync([.. remote, @"C:\local"]));
        await shelf.RefreshStatusAsync();
        await shelf.RefreshStatusAsync();
        // Three timeouts of 100 ms. Waiting for each of the 20 paths would take 6 seconds; the rest is room for a busy computer.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
        Assert.Equal(1 + 3, _shell.Calls); // one stuck remote probe, three local ones
        Assert.All(shelf.Items.Where(i => i.IsNetworkPath), i => Assert.Equal(ShelfItemStatus.Inaccessible, i.Status));
        Assert.Equal(ShelfItemStatus.Available, shelf.Items.Single(i => !i.IsNetworkPath).Status);

        _shell.Network.Set();
        await Eventually.True(() =>
        {
            shelf.RefreshStatusAsync().Wait();
            return shelf.Items.All(i => i.Status == ShelfItemStatus.Available);
        });
    }

    [Fact]
    public async Task Refresh_marks_missing_items_and_only_signals_changes()
    {
        _shell.Add(@"C:\a.txt");
        var shelf = NewService();
        await shelf.AddAsync([@"C:\a.txt"]);
        var changes = 0;
        shelf.Changed += () => changes++;
        await shelf.RefreshStatusAsync();
        Assert.Equal(0, changes);
        _shell.Files.Clear();
        await shelf.RefreshStatusAsync();
        Assert.Equal(1, changes);
        Assert.Equal(ShelfItemStatus.Missing, shelf.Items[0].Status);
        Assert.Equal(5, shelf.Items[0].SizeBytes);
    }

    [Fact]
    public async Task Persists_only_when_enabled()
    {
        _shell.Add(@"C:\a.txt", @"C:\b.txt");
        var shelf = NewService();
        await shelf.AddAsync([@"C:\a.txt"]);
        shelf.Dispose();
        using (var restarted = NewService()) Assert.Empty(restarted.Items); // two at once would overwrite each other

        shelf = NewService();
        await shelf.AddAsync([@"C:\a.txt"]);
        _settings.Update(s => s with { ShelfPersistent = true });
        await shelf.AddAsync([@"C:\b.txt"]);
        shelf.Dispose();
        var restored = NewService();
        await Eventually.True(() => restored.Items.Count == 2);
        Assert.All(restored.Items, i => Assert.Equal(ShelfItemStatus.Unchecked, i.Status));

        _settings.Update(s => s with { ShelfPersistent = false });
        restored.Dispose();
        _settings.Update(s => s with { ShelfPersistent = true });
        var empty = NewService();
        await Task.Delay(100);
        Assert.Empty(empty.Items);
    }

    [Fact]
    public async Task Paths_left_behind_are_deleted_at_the_next_start_when_saving_is_off()
    {
        _shell.Add(@"C:\a.txt");
        _settings.Update(s => s with { ShelfPersistent = true });
        var shelf = NewService();
        await shelf.AddAsync([@"C:\a.txt"]);
        shelf.Dispose();
        _settings.Update(s => s with { ShelfPersistent = false }); // nobody listens, as when ISLAND ends before it could delete them
        NewService().Dispose();

        _settings.Update(s => s with { ShelfPersistent = true });
        var later = NewService();
        later.Dispose(); // waits for the load
        Assert.Empty(later.Items);
    }
}
