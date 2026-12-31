using Island.Core.Clipboard;
using Island.Core.Platform;
using Island.Core.Settings;

namespace Island.Core.Tests.Clipboard;

public sealed class ClipboardServiceTests : IDisposable
{
    private sealed class FakeMonitor : IClipboardMonitor
    {
        public Func<string?, bool>? Accept { get; set; }
        public event Action<ClipContent>? Captured;
        public bool Running { get; private set; }
        public ClipItem? Written { get; private set; }
        public void Start() => Running = true;
        public void Stop() => Running = false;
        public Task<bool> WriteAsync(ClipItem item)
        {
            Written = item;
            return Task.FromResult(true);
        }
        public void Copy(string text, string? app = "notepad.exe")
        {
            if (Running && Accept!(app)) Captured!(ClipContent.FromText(text, app));
        }
        public void Raise(ClipContent content) => Captured!(content);
    }

    private readonly TempDatabase _temp = new();
    private readonly FakeMonitor _monitor = new();
    private readonly TestSettings _settings = new();
    private readonly ClipboardService _service;

    public ClipboardServiceTests() =>
        _service = new(new ClipboardStore(_temp.Database, new TestProtector(), NullLog.Instance), _monitor, _settings, NullLog.Instance);

    public void Dispose()
    {
        _service.Dispose();
        _temp.Dispose();
    }

    [Fact]
    public void Excluded_apps_are_never_read()
    {
        _monitor.Copy("secret", "BITWARDEN.EXE");
        _monitor.Copy("fine");
        Assert.Equal("fine", Assert.Single(_service.Search(null)).Text);
        Assert.False(_monitor.Accept!("1password.exe"));
        Assert.True(ClipboardService.IsExcluded(["keepass"], "KeePass.exe"));
        Assert.True(_monitor.Accept!(null));
    }

    [Fact]
    public void Pause_drops_new_items_including_one_already_being_read()
    {
        _service.IsPaused = true;
        _monitor.Copy("a");
        _monitor.Raise(ClipContent.FromText("b", null));
        Assert.Empty(_service.Search(null));
        _service.IsPaused = false;
        _monitor.Copy("c");
        Assert.Single(_service.Search(null));
    }

    [Fact]
    public void Sensitive_text_follows_the_setting()
    {
        _monitor.Copy("4111 1111 1111 1111");
        Assert.Empty(_service.Search(null));
        _settings.Update(s => s with { ClipboardSkipSensitive = false });
        _monitor.Copy("4111 1111 1111 1111");
        Assert.Single(_service.Search(null));
    }

    [Fact]
    public void Disabling_stops_the_monitor_but_keeps_history()
    {
        _monitor.Copy("a");
        _settings.Update(s => s with { ClipboardEnabled = false });
        Assert.False(_monitor.Running);
        Assert.Single(_service.Search(null));
        _settings.Update(s => s with { ClipboardEnabled = true });
        Assert.True(_monitor.Running);
    }

    [Fact]
    public async Task Lower_limit_applies_to_existing_history()
    {
        for (var i = 0; i < 10; i++) _monitor.Copy("item " + i);
        _settings.Update(s => s with { ClipboardMaxItems = 4 });
        await Eventually.True(() => _service.Search(null).Count == 4);
    }

    [Fact]
    public async Task Copy_writes_the_item_and_moves_it_to_the_top()
    {
        _monitor.Copy("a");
        _monitor.Copy("b");
        Assert.True(await _service.CopyAsync(_service.Search("a")[0].Id));
        Assert.Equal("a", _monitor.Written!.Text);
        Assert.Equal("a", _service.Search(null)[0].Text);
        Assert.False(await _service.CopyAsync(999));
    }

    [Fact]
    public void Storage_failure_is_contained()
    {
        _temp.Database.Dispose();
        _monitor.Copy("a");
        Assert.Empty(_service.Search(null));
        _service.Clear(true);
    }
}
