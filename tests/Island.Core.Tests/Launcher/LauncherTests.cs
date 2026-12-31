using Island.Core.Launcher;
using Island.Core.Platform;
using Island.Core.Storage;

namespace Island.Core.Tests.Launcher;

public class FuzzyMatcherTests
{
    private static int Score(string query, string name)
    {
        var folded = FuzzyMatcher.Fold(name);
        return FuzzyMatcher.Score(FuzzyMatcher.Fold(query), folded, FuzzyMatcher.WordStarts(name, folded));
    }

    [Theory]
    [InlineData("word", "Word", "WordPad", "Microsoft Word", "Crossword", "Notepad")]
    [InlineData("vsc", "VSCodium", "Visual Studio Code", "Calculator")]
    [InlineData("vis code", "Visual Studio Code", "Codex")]
    [InlineData("pp", "PPTools", "PowerPoint", "Snapper", "Paint")]
    [InlineData("ntpd", "Notepad", "Inputs")]
    public void Orders_by_match_quality(string query, params string[] best)
    {
        var scores = best.Select(n => Score(query, n)).ToArray();
        Assert.Equal(scores.OrderByDescending(s => s), scores);
        Assert.Equal(0, scores[^1]);
        Assert.Equal(scores.Length, scores.Distinct().Count());
    }

    [Fact]
    public void Folds_case_and_accents()
    {
        Assert.True(Score("EDITEUR", "Éditeur de texte") > 900);
        Assert.True(Score("istanbul", "İstanbul Rehberi") > 0);
        Assert.Equal(0, Score("", "Notepad"));
        Assert.Equal(0, Score(new string('a', 1000), new string('a', 2000)));
    }
}

public class ShortcutRulesTests
{
    [Theory]
    [InlineData(LaunchKind.Website, "github.com/x", "https://github.com/x")]
    [InlineData(LaunchKind.Website, "http://localhost:3000", "http://localhost:3000/")]
    [InlineData(LaunchKind.Executable, @"c:/tools/app.EXE", @"C:\tools\app.EXE")]
    [InlineData(LaunchKind.Folder, @"\\nas\share", @"\\nas\share")]
    public void Accepts(LaunchKind kind, string input, string expected)
    {
        Assert.Null(ShortcutRules.Validate(kind, input, out var target));
        Assert.Equal(expected, target);
    }

    [Theory]
    [InlineData(LaunchKind.Website, "javascript:alert(1)")]
    [InlineData(LaunchKind.Website, "file:///C:/Windows/System32/cmd.exe")]
    [InlineData(LaunchKind.Website, "ms-settings://display")]
    [InlineData(LaunchKind.Website, "https://user:pw@example.com")]
    [InlineData(LaunchKind.Website, "")]
    [InlineData(LaunchKind.Executable, @"C:\Windows\System32\cmd.exe /c calc")]
    [InlineData(LaunchKind.Executable, "\"C:\\a.exe\" --flag")]
    [InlineData(LaunchKind.Executable, @"C:\a\run.bat")]
    [InlineData(LaunchKind.Executable, @"C:\a\run.ps1")]
    [InlineData(LaunchKind.Executable, @"\\evil\share\a.exe")]
    [InlineData(LaunchKind.Executable, "cmd.exe")]
    [InlineData(LaunchKind.Folder, @"..\x")]
    [InlineData(LaunchKind.PackagedApp, "x!y")]
    public void Rejects(LaunchKind kind, string input) => Assert.NotNull(ShortcutRules.Validate(kind, input, out _));

    [Theory]
    [InlineData("https://a.com", LaunchKind.Website)]
    [InlineData(@"C:\a\b.exe", LaunchKind.Executable)]
    [InlineData(@"C:\a", LaunchKind.Folder)]
    [InlineData("word", null)]
    public void Recognizes_shortcut_targets(string query, LaunchKind? kind) => Assert.Equal(kind, ShortcutRules.Recognize(query));
}

public sealed class LauncherServiceTests : IDisposable
{
    private sealed class FakeShell : IAppShell
    {
        public List<InstalledApp> Apps { get; } = [new("Notepad", "Microsoft.WindowsNotepad_x!App"), new("Notes", "notes"), new("Paint", "paint")];
        public List<LaunchItem> Launched { get; } = [];
        public int Reads;
        public Task<IReadOnlyList<InstalledApp>> GetAppsAsync()
        {
            Reads++;
            return Task.FromResult<IReadOnlyList<InstalledApp>>([.. Apps]);
        }
        public Task<byte[]?> GetIconAsync(LaunchItem item, int size) => Task.FromResult<byte[]?>(null);
        public Task<string?> LaunchAsync(LaunchItem item)
        {
            Launched.Add(item);
            return Task.FromResult<string?>(null);
        }
    }

    private readonly TempDatabase _temp = new();
    private readonly FakeShell _shell = new();
    private readonly TestSettings _settings = new();
    private readonly TestClock _clock = new();
    private LauncherService _launcher;

    public LauncherServiceTests() => _launcher = NewService();
    private LauncherService NewService() => new(_shell, _settings, new LaunchHistory(_temp.Database, NullLog.Instance, _clock), NullLog.Instance, _clock);
    public void Dispose()
    {
        _launcher.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public async Task Usage_reorders_equal_matches_and_survives_restart()
    {
        await _launcher.RefreshAsync();
        Assert.Equal("Notes", _launcher.Search("not")[0].Name); // shorter name
        for (var i = 0; i < 3; i++) Assert.Null(await _launcher.LaunchAsync(_launcher.Search("notepad")[0]));
        _launcher.Dispose();
        _launcher = NewService();
        await _launcher.RefreshAsync();
        Assert.Equal("Notepad", _launcher.Search("not")[0].Name);
        Assert.Equal(3, _launcher.Search("not")[0].LaunchCount);
        Assert.Equal("Notepad", Assert.Single(_launcher.Recent).Name);
    }

    [Fact]
    public async Task Pins_persist_leave_recents_and_disappear_when_uninstalled()
    {
        await _launcher.RefreshAsync();
        var paint = _launcher.Search("paint")[0];
        await _launcher.LaunchAsync(paint);
        _launcher.SetPinned(paint, true);
        _launcher.SetPinned(paint, true);
        Assert.True(Assert.Single(_launcher.Pinned).Pinned);
        Assert.Empty(_launcher.Recent);

        _shell.Apps.RemoveAll(a => a.Name == "Paint");
        _clock.Advance(TimeSpan.FromMinutes(2));
        await _launcher.RefreshAsync();
        Assert.Empty(_launcher.Pinned);
        Assert.NotNull(await _launcher.LaunchAsync(paint));
        Assert.Single(_shell.Launched);
        Assert.Single(_settings.Current.PinnedApps); // back when reinstalled
    }

    [Fact]
    public async Task Edited_settings_cannot_launch_arbitrary_targets()
    {
        Assert.NotNull(await _launcher.LaunchAsync(new("app:cmd /c calc", "Paint", LaunchKind.Win32App, "cmd /c calc")));
        Assert.NotNull(await _launcher.LaunchAsync(new("custom:1", "Docs", LaunchKind.Executable, @"C:\x\evil.bat")));
        Assert.NotNull(await _launcher.LaunchAsync(new("custom:2", "Site", LaunchKind.Website, "file:///C:/x.exe")));
        Assert.Empty(_shell.Launched);

        // The id decides; a tampered target is ignored.
        await _launcher.LaunchAsync(new("app:paint", "Paint", LaunchKind.Win32App, "something-else"));
        Assert.Equal("paint", _shell.Launched[0].Target);
    }

    [Fact]
    public void Custom_shortcuts()
    {
        Assert.Null(_launcher.AddCustom("", LaunchKind.Website, "github.com"));
        Assert.NotNull(_launcher.AddCustom("Again", LaunchKind.Website, "https://github.com/"));
        var item = Assert.Single(_launcher.Search("github"));
        _launcher.SetPinned(item, true);
        _launcher.RemoveCustom(item.Id);
        Assert.Empty(_launcher.Search("github"));
        Assert.Empty(_launcher.Pinned);
    }

    [Fact]
    public async Task Refresh_is_throttled()
    {
        await _launcher.RefreshAsync();
        await _launcher.RefreshAsync();
        Assert.Equal(1, _shell.Reads);
        _clock.Advance(TimeSpan.FromMinutes(2));
        await _launcher.RefreshAsync();
        Assert.Equal(2, _shell.Reads);
    }

    [Fact]
    public async Task Setting_the_clock_back_does_not_keep_the_old_list()
    {
        await _launcher.RefreshAsync();
        _clock.Advance(TimeSpan.FromDays(-30));
        await _launcher.RefreshAsync();
        Assert.Equal(2, _shell.Reads);
    }

    [Fact]
    public void Damaged_history_counts_as_none()
    {
        using (var db = _temp.Database.Open())
            db.Execute("INSERT INTO launches VALUES('app:x', 'X', 1, 'x', 1, 9223372036854775807)");
        Assert.Empty(new LaunchHistory(_temp.Database, NullLog.Instance, _clock).Items);
    }

    [Fact]
    public void History_is_bounded()
    {
        var history = new LaunchHistory(_temp.Database, NullLog.Instance, _clock);
        for (var i = 0; i < LaunchHistory.MaxRows + 20; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            history.Record(new("app:" + i, "App", LaunchKind.Win32App, "" + i));
        }
        Assert.Equal(LaunchHistory.MaxRows, history.Items.Count);
        Assert.Equal(LaunchHistory.MaxRows, new LaunchHistory(_temp.Database, NullLog.Instance, _clock).Items.Count);
        Assert.False(history.Items.ContainsKey("app:0"));
    }
}
