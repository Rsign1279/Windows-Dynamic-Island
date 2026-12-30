using Island.Core.Activities;
using Island.Core.Settings;

namespace Island.Core.Tests.Activities;

public class ActivitySchedulerTests
{
    private readonly ManualTime _time = new();
    private readonly ActivityScheduler _s;
    private readonly List<IslandPresentation> _seen = [];
    public ActivitySchedulerTests() { _s = new(_time); _s.Changed += _seen.Add; }

    private static readonly Activity Music = new("media", ActivityKind.Media, ActivityPriority.Ambient, IslandSize.Compact, "Song");
    private static readonly Activity Agents = new("agents", ActivityKind.Agents, ActivityPriority.Ambient, IslandSize.Compact, "2 agents");
    private static Activity Approval(string id = "a1") => new($"approval:{id}", ActivityKind.Approval, ActivityPriority.Approval, IslandSize.Peek, "Agent requires attention");
    private static Activity Done(int i = 1, double seconds = 4) => new($"done:{i}", ActivityKind.Notification, ActivityPriority.Completion, IslandSize.Peek, "Finished", Lifetime: TimeSpan.FromSeconds(seconds));
    private string? Primary => _s.Current.Primary?.Id;
    private void Wait(double seconds) => _time.Advance(TimeSpan.FromSeconds(seconds));

    [Fact] public void Starts_dormant() => Assert.Equal(IslandPresentation.Dormant, _s.Current);

    [Fact]
    public void Completion_interrupts_music_then_music_returns()
    {
        _s.Post(Music); _s.Post(Done());
        Assert.Equal("done:1", Primary);
        Assert.Contains(_s.Current.Satellites, a => a.Kind == ActivityKind.Media);
        Wait(4.1);
        Assert.Equal("media", Primary);
    }

    [Theory]
    [InlineData(ActivityKind.Clipboard)]
    [InlineData(ActivityKind.Launcher)]
    [InlineData(ActivityKind.Settings)]
    public void Nothing_replaces_a_panel_the_user_opened(ActivityKind kind)
    {
        _s.OpenUser(kind);
        _s.Post(Music); _s.Post(Approval()); _s.Post(Done());
        _s.Post(Music with { Title = "Next song" });
        Assert.Equal(kind, _s.Current.Primary!.Kind);
        Assert.Equal(IslandSize.Expanded, _s.Current.Size);
        Assert.Equal(ActivityKind.Approval, _s.Current.Satellites[0].Kind);
        _s.CloseUser();
        Assert.Equal("approval:a1", Primary);
    }

    [Fact]
    public void Transients_do_not_expire_while_hidden_behind_something_else()
    {
        _s.Post(Done()); Wait(1); _s.Post(Approval()); Wait(60);
        _s.Withdraw("approval:a1");
        Assert.Equal("done:1", Primary);
        Wait(2.9); Assert.Equal("done:1", Primary);
        Wait(0.2); Assert.Null(Primary);
    }

    [Fact]
    public void Hover_pauses_expiry()
    {
        _s.Post(Done()); _s.SetHover(true); Wait(30);
        Assert.Equal("done:1", Primary);
        _s.SetHover(false); Wait(4.1);
        Assert.Null(Primary);
    }

    [Fact]
    public void Second_approval_does_not_replace_the_one_on_screen()
    {
        _s.Post(Approval("first")); _s.Post(Approval("second"));
        Assert.Equal("approval:first", Primary);
        _s.Withdraw("approval:first");
        Assert.Equal("approval:second", Primary);
    }

    [Fact]
    public void Dismissed_approval_stays_reachable_as_a_satellite()
    {
        _s.Post(Music); _s.Post(Approval()); _s.Dismiss("approval:a1");
        Assert.Equal("media", Primary);
        Assert.Equal(ActivityKind.Approval, Assert.Single(_s.Current.Satellites).Kind);
        _s.Post(Approval() with { Detail = "still waiting" });
        Assert.Equal("media", Primary);
    }

    [Fact]
    public void Resolving_the_last_approval_closes_the_review_panel()
    {
        _s.Post(Approval("a")); _s.Post(Approval("b")); _s.OpenUser(ActivityKind.Approval);
        _s.Withdraw("approval:a");
        Assert.True(_s.Current.IsUserSession);
        _s.Withdraw("approval:b");
        Assert.False(_s.Current.IsUserSession);
    }

    [Fact]
    public void Drag_covers_an_open_panel_and_returns_to_it()
    {
        _s.OpenUser(ActivityKind.Clipboard); _s.Post(Approval()); _s.BeginDrag();
        Assert.Equal((ActivityKind.FileShelf, IslandSize.Peek), (_s.Current.Primary!.Kind, _s.Current.Size));
        _s.EndDrag(dropped: false);
        Assert.Equal(ActivityKind.Clipboard, _s.Current.Primary!.Kind);
        _s.BeginDrag(); _s.EndDrag(dropped: true);
        Assert.Equal((ActivityKind.FileShelf, IslandSize.Expanded), (_s.Current.Primary!.Kind, _s.Current.Size));
    }

    [Theory]
    [InlineData(FullscreenBehavior.Hide, null)]
    [InlineData(FullscreenBehavior.ShowUrgentOnly, "approval:a1")]
    [InlineData(FullscreenBehavior.AlwaysShow, "approval:a1")]
    public void Fullscreen_filters(FullscreenBehavior behavior, string? expected)
    {
        _s.Configure(QuietMode.Off, behavior);
        _s.Post(Music); _s.Post(Done()); _s.SetFullscreen(true);
        if (behavior != FullscreenBehavior.AlwaysShow) { Assert.Null(Primary); Assert.Empty(_s.Current.Satellites); }
        _s.Post(Approval());
        Assert.Equal(expected, Primary);
        _s.Withdraw("approval:a1"); _s.SetFullscreen(false);
        Assert.Equal("done:1", Primary); // kept, not lost, while fullscreen
    }

    [Fact]
    public void Quiet_modes()
    {
        _s.Post(Music); _s.Configure(QuietMode.ApprovalsOnly, default); _s.Post(Done());
        Assert.Equal("media", Primary);
        _s.Post(Approval()); Assert.Equal("approval:a1", Primary);
        _s.Configure(QuietMode.Silent, default);
        Assert.Equal("media", Primary);
        Assert.Contains(_s.Current.Satellites, a => a.Kind == ActivityKind.Approval);
    }

    [Fact]
    public void Flood_of_completions_is_bounded_and_keeps_important_ones()
    {
        _s.Post(new("fail", ActivityKind.Notification, ActivityPriority.Failure, IslandSize.Peek, "Failed", Lifetime: TimeSpan.FromSeconds(5)));
        for (var i = 0; i < 500; i++) _s.Post(Done(i));
        Assert.Equal("fail", Primary);
        Wait(120);
        Assert.Null(Primary);
        Assert.Equal(ActivityScheduler.MaxQueuedTransients, _seen.Select(p => p.Primary?.Id).OfType<string>().Distinct().Count());
    }

    [Fact]
    public void Identical_posts_do_not_raise_changes()
    {
        _s.Post(Music); var n = _seen.Count;
        for (var i = 0; i < 100; i++) _s.Post(Music);
        Assert.Equal(n, _seen.Count);
    }

    [Fact]
    public void Hover_opens_home_only_when_nothing_else_is_live()
    {
        _s.SetHover(true); Assert.Equal(ActivityKind.Home, _s.Current.Primary!.Kind);
        _s.Post(Music); Assert.Equal(("media", IslandSize.Peek), (Primary, _s.Current.Size));
        _s.SetHover(false); Assert.Equal(IslandSize.Compact, _s.Current.Size);
    }

    [Fact]
    public void Music_and_agents_together_show_a_satellite()
    {
        _s.Post(Agents); _s.Post(Music);
        Assert.Equal("media", Primary);
        Assert.Equal("agents", Assert.Single(_s.Current.Satellites).Id);
    }

    [Fact]
    public async Task Concurrent_use_ends_consistent()
    {
        using var s = new ActivityScheduler();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(t => Task.Run(() =>
        {
            for (var i = 0; i < 2000; i++)
            {
                s.Post(Done(t * 10 + i % 10, 0.001)); s.Post(Music); s.SetHover(i % 3 == 0);
                if (i % 5 == 0) s.OpenUser(ActivityKind.Clipboard); else s.CloseUser();
                s.Withdraw($"done:{t * 10 + i % 10}");
            }
        })));
        s.CloseUser(); s.SetHover(false);
        Assert.Equal("media", s.Current.Primary?.Id);
    }
}
