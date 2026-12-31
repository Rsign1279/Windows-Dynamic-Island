using System.Collections.Concurrent;
using Island.Core.Media;
using Island.Core.Platform;
using Island.Windows.Media;
using Windows.Media.Control;

namespace Island.Windows.Tests.Media;

/// <summary>Uses real sessions, so these run one at a time and in a signed-in desktop session.</summary>
[Collection("media")]
public sealed class MediaServiceTests : IDisposable
{
    private sealed class ListLog : ILog
    {
        public readonly ConcurrentQueue<string> Lines = new();
        public void Info(string area, string message) => Lines.Enqueue($"{area}: {message}");
        public void Error(string area, string message, Exception? ex = null) => Lines.Enqueue($"{area}: {message} {ex?.GetType().Name} {ex?.Message}");
    }

    private readonly ListLog _log = new();
    private readonly MediaService _media;

    public MediaServiceTests() => _media = new MediaService(_log) { PinnedSessionId = TestPlayer.AppId };
    public void Dispose() => _media.Dispose();

    private Task Until(TestPlayer player, Func<MediaSnapshot?, bool> condition) => Wait.UntilAsync(() => condition(_media.Current), () => Describe(player));

    /// <summary>
    /// Waits for a track with its picture. After fast skipping on a busy computer Windows itself can lose the picture for good:
    /// a session of our own does not have it either. Only then the player reports the track once more.
    /// </summary>
    private async Task UntilPicture(TestPlayer player, string title)
    {
        for (var attempt = 0; ; attempt++)
        {
            await Until(player, c => c?.Title == title);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 6)
            {
                if (_media.Current is { Artwork: not null } c && c.Title == title) return;
                await Task.Delay(20);
            }
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var details = await manager.GetSessions().First(s => s.SourceAppUserModelId == TestPlayer.AppId).TryGetMediaPropertiesAsync();
            Assert.True(details.Title == title && details.Thumbnail is null && attempt < 3, $"Windows has the picture of {details.Title}, ISLAND does not. {Describe(player)}");
            player.Send("again");
        }
    }

    private string Describe(TestPlayer player)
    {
        var c = _media.Current;
        return $"""
            Now: {c?.SessionId} "{c?.Title}" / "{c?.Artist}" {c?.State} {c?.Commands} {c?.Position} of {c?.Duration}, artwork {c?.Artwork?.Bytes.Length}
            Sessions: {string.Join(", ", _media.Sessions)}
            Log: {string.Join(" | ", _log.Lines)}
            Player: {player.Output}
            """;
    }

    [Fact]
    public async Task Detects_a_real_session_with_details_artwork_and_palette()
    {
        using var player = new TestPlayer();
        await UntilPicture(player, "Test Track 1");
        await Until(player, c => c is { State: PlaybackState.Playing, Duration: not null });
        var c = _media.Current!;
        Assert.Equal(("Test Artist 1", "Generated for testing"), (c.Artist, c.Album));
        Assert.False(string.IsNullOrWhiteSpace(c.AppName));
        Assert.Equal(180, c.Duration!.Value.TotalSeconds, 1.0);
        Assert.InRange(PlaybackClock.PositionAt(c, DateTimeOffset.UtcNow)!.Value.TotalSeconds, 0, 60);
        Assert.True(c.Commands.HasFlag(MediaCommands.Play | MediaCommands.Pause | MediaCommands.Next | MediaCommands.Previous), Describe(player));
        Assert.False(c.Artwork!.Palette.IsFallback);
        Assert.NotEqual(Palette.Neutral, c.Artwork.Palette);
        Assert.Contains(_media.Sessions, s => s.Id == TestPlayer.AppId);
    }

    [Fact]
    public async Task Commands_reach_the_player_and_come_back_as_state()
    {
        using var player = new TestPlayer("--tracks 3");
        await UntilPicture(player, "Test Track 1");
        var first = _media.Current!;

        Assert.True(await _media.NextAsync());
        await UntilPicture(player, "Test Track 2");
        await Until(player, c => c?.Artwork is { } a && a.Hash != first.Artwork!.Hash); // the previous one can come first
        Assert.True(player.Has("COMMAND Next"), player.Output);
        Assert.NotEqual(first.TrackKey, _media.Current!.TrackKey);
        Assert.Equal(NavigationDirection.Next, _media.Direction);

        Assert.True(await _media.PreviousAsync());
        await UntilPicture(player, "Test Track 1");
        await Until(player, c => c?.Artwork?.Hash == first.Artwork!.Hash);
        Assert.True(player.Has("COMMAND Previous"), player.Output);
        Assert.Equal(NavigationDirection.Previous, _media.Direction);

        Assert.True(await _media.PlayPauseAsync());
        await Until(player, c => c?.State == PlaybackState.Paused);
        Assert.True(player.Has("COMMAND Pause"), player.Output);
        Assert.True(await _media.PlayPauseAsync());
        await Until(player, c => c?.State == PlaybackState.Playing);
        Assert.True(player.Has("COMMAND Play"), player.Output);
    }

    [Fact]
    public async Task Seek_reaches_the_player()
    {
        using var player = new TestPlayer();
        await Until(player, c => c is { Title: "Test Track 1", Duration: not null } && c.Commands.HasFlag(MediaCommands.Seek));
        Assert.True(await _media.SeekAsync(TimeSpan.FromSeconds(90)));
        await Wait.UntilAsync(() => player.Output.Contains("SEEK 90"), () => Describe(player));
        await Until(player, c => PlaybackClock.PositionAt(c!, DateTimeOffset.UtcNow) is { TotalSeconds: >= 89 and < 120 });
    }

    [Fact]
    public async Task Missing_controls_are_reported_as_missing()
    {
        using var player = new TestPlayer("--tracks 1");
        await Until(player, c => c is { Title: "Test Track 1" });
        Assert.Equal(MediaCommands.None, _media.Current!.Commands & (MediaCommands.Next | MediaCommands.Previous));
    }

    [Fact]
    public async Task Burst_of_track_changes_ends_consistent()
    {
        using var player = new TestPlayer("--tracks 30");
        await UntilPicture(player, "Test Track 1");
        var mixed = new ConcurrentQueue<string>();
        _media.Changed += () =>
        {
            if (_media.Current is { } c && c.Title?.Split(' ')[^1] != c.Artist?.Split(' ')[^1]) mixed.Enqueue($"{c.Title} by {c.Artist}");
        };
        player.Send("rapid");
        await UntilPicture(player, "Test Track 30");
        var hash = _media.Current!.Artwork!.Hash;
        await Task.Delay(1000);
        Assert.Equal(("Test Track 30", hash), (_media.Current!.Title, _media.Current.Artwork!.Hash));
        Assert.Empty(mixed);
    }

    [Fact]
    public async Task Gap_between_tracks_never_shows_as_missing()
    {
        using var player = new TestPlayer("--gap --tracks 4");
        await Until(player, c => c is { Title: "Test Track 1" });
        var blanks = new ConcurrentQueue<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _media.Changed += () =>
        {
            // The gap takes 150 ms. On a busy machine Windows can take over a second to report the next track, and then a blank is right.
            var ms = clock.ElapsedMilliseconds;
            if (_media.Current is not { Title: not null } && ms < TrackCoordinator.BlankGrace.TotalMilliseconds) blanks.Enqueue($"{ms} ms: {_media.Current?.ToString() ?? "no session"}");
        };
        player.Send("next");
        await Until(player, c => c is { Title: "Test Track 2" });
        Assert.True(blanks.IsEmpty, $"{string.Join(" | ", blanks)}\n{Describe(player)}");
    }

    [Fact]
    public async Task Killed_player_disappears_and_commands_fail_cleanly()
    {
        using var player = new TestPlayer();
        await Until(player, c => c is { Title: "Test Track 1" });
        player.Kill();
        _ = await _media.NextAsync(); // may still race the disappearance; it must only not throw
        await Until(player, c => c?.SessionId != TestPlayer.AppId);
        using var again = new TestPlayer();
        await Until(again, c => c is { SessionId: TestPlayer.AppId, Title: "Test Track 1" });
    }

    [Fact]
    public async Task Volume_is_null_or_works()
    {
        using var player = new TestPlayer("--tone");
        await Until(player, c => c is { Title: "Test Track 1" });
        await Task.Delay(3000); // two looks for the audio session
        // Machines without an audio device, such as build agents, have no audio session to control.
        if (_media.GetVolume() is null)
        {
            Assert.False(_media.Current!.Commands.HasFlag(MediaCommands.Volume));
            Assert.False(_media.SetVolume(0.5));
            return;
        }
        Assert.True(_media.SetVolume(0.5));
        Assert.Equal(0.5, _media.GetVolume()!.Value, 0.01);
        Assert.True(_media.SetVolume(1));
    }
}
