using Island.Core.Platform;
using Island.Core.Settings;

namespace Island.Core.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly AppPaths _paths = new(Path.Combine(Path.GetTempPath(), "island-" + Guid.NewGuid().ToString("N")));
    public SettingsStoreTests() => Directory.CreateDirectory(_paths.Root);
    public void Dispose() => Directory.Delete(_paths.Root, true);
    private SettingsStore Open(string? json = null)
    {
        if (json is not null) File.WriteAllText(_paths.Settings, json);
        return new(_paths, NullLog.Instance);
    }

    [Fact]
    public void Round_trips()
    {
        Open().Update(s => s with { Scale = 1.25, Quiet = QuietMode.Silent, UsageThresholds = [50, 95] });
        var again = Open().Current;
        Assert.Equal((1.25, QuietMode.Silent), (again.Scale, again.Quiet));
        Assert.Equal([50, 95], again.UsageThresholds);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"scale\": ")]
    [InlineData("[1,2]")]
    [InlineData("null")]
    [InlineData("\0\0\0\0")]
    [InlineData("""{ "scale": 1.2, "scale": 1.3 }""")]
    public void Corrupt_file_falls_back_and_is_kept(string text)
    {
        Assert.Equal(1.0, Open(text).Current.Scale);
        Assert.Equal(text, File.ReadAllText(Assert.Single(Directory.GetFiles(_paths.Root, "settings.corrupt-*"))));
    }

    [Fact]
    public void One_bad_value_does_not_lose_the_rest()
    {
        var s = Open("""{ "scale": "huge", "quiet": "NoSuchMode", "offsetY": 20, "clipboardExcludedApps": null, "unknown": 1 }""").Current;
        Assert.Equal((1.0, QuietMode.Off, 20.0), (s.Scale, s.Quiet, s.OffsetY));
        Assert.Empty(s.ClipboardExcludedApps);
    }

    [Fact]
    public void Out_of_range_values_are_clamped()
    {
        var s = Open("""{ "scale": 99, "usageRefreshMinutes": 0, "clipboardMaxItems": -5, "usageThresholds": [0, 500, 90, 90, 50] }""").Current;
        Assert.Equal((1.5, 1, 10), (s.Scale, s.UsageRefreshMinutes, s.ClipboardMaxItems));
        Assert.Equal([50, 90], s.UsageThresholds);
    }

    /// <summary>A virus scanner or editor can hold the file for a moment. That must not cost the user their settings.</summary>
    [Fact]
    public void A_file_that_was_locked_at_startup_is_kept_before_it_is_replaced()
    {
        File.WriteAllText(_paths.Settings, """{ "scale": 1.25 }""");
        SettingsStore store;
        using (new FileStream(_paths.Settings, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) store = Open();
        Assert.Equal(1.0, store.Current.Scale);
        store.Update(s => s with { AutoHide = true });
        store.Update(s => s with { AutoHide = false });
        Assert.Contains("1.25", File.ReadAllText(Assert.Single(Directory.GetFiles(_paths.Root, "settings.unread-*"))));
    }

    [Fact]
    public void A_file_that_is_still_locked_is_not_replaced()
    {
        File.WriteAllText(_paths.Settings, """{ "scale": 1.25 }""");
        using (new FileStream(_paths.Settings, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var store = Open();
            store.Update(s => s with { AutoHide = true });
            Assert.True(store.LastSaveFailed);
            Assert.True(store.Current.AutoHide);
        }
        Assert.Equal(1.25, Open().Current.Scale);
    }

    [Theory]
    [InlineData("{ broken", 1), InlineData("""{ "version": 99 }""", 0)]
    public void Starting_again_and_again_does_not_pile_up_backups(string text, int expected)
    {
        File.WriteAllText(_paths.Settings, text);
        for (var i = 0; i < 5; i++) { Open(); Thread.Sleep(2); }
        Assert.Equal(expected, Directory.GetFiles(_paths.Root, "settings.*-*").Length);
    }

    [Fact]
    public void Newer_version_is_backed_up()
    {
        Open("""{ "version": 99, "scale": 1.2 }""").Update(s => s with { AutoHide = true });
        Assert.Single(Directory.GetFiles(_paths.Root, "settings.v99-*"));
        Assert.Equal(1.2, Open().Current.Scale);
    }

    [Fact]
    public void Changed_is_raised_once_and_only_for_real_changes()
    {
        var store = Open(); var n = 0; store.Changed += (_, _) => n++;
        store.Update(s => s); store.Update(s => s with { Scale = 1.0 }); store.Update(s => s with { Scale = 1.1 });
        Assert.Equal(1, n);
    }

    [Fact]
    public void Unwritable_location_keeps_running()
    {
        var file = Path.Combine(_paths.Root, "not-a-folder"); File.WriteAllText(file, "");
        var store = new SettingsStore(new AppPaths(Path.Combine(file, "x")), NullLog.Instance);
        store.Update(s => s with { Scale = 1.3 });
        Assert.True(store.LastSaveFailed); Assert.Equal(1.3, store.Current.Scale);
    }
}
