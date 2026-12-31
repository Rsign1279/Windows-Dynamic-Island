using System.Collections.Concurrent;
using Island.Core.Media;
using Island.Core.Platform;
using Island.Windows.Media;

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
    public void Dispose()
    {
        _media.Dispose();
        if (Environment.GetEnvironmentVariable("ISLAND_MEDIA_LOGS") is not { Length: > 0 } folder) return;
        if (!_log.Lines.Any(l => l.Contains("FAILED") || l.Contains("EMPTY") || l.Contains("read canceled") || l.Contains("by us False") || l.Contains("picture=False"))) return;
        File.WriteAllLines(Path.Combine(folder, $"{Environment.GetEnvironmentVariable("ISLAND_MEDIA_NAME")}-{Guid.NewGuid():N}.log"), _log.Lines);
    }

    private Task Until(TestPlayer player, Func<MediaSnapshot?, bool> condition) => Wait.UntilAsync(() => condition(_media.Current), () => Describe(player));

    private string Describe(TestPlayer player)
    {
        var c = _media.Current;
        return $"""
            Now: {c?.SessionId} "{c?.Title}" / "{c?.Artist}" {c?.State} {c?.Commands} {c?.Position} of {c?.Duration}, artwork {c?.Artwork?.Bytes.Length}
            Sessions: {string.Join(", ", _media.Sessions)}
            Log: {string.Join("\n  ", _log.Lines)}
            Player: {player.Output}
            """;
    }

    [Fact]
    public async Task Detects_a_real_session_with_details_artwork_and_palette()
    {
        using var player = new TestPlayer();
        await Until(player, c => c is { Title: "Test Track 1", Artwork: not null, State: PlaybackState.Playing, Duration: not null });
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
        await Until(player, c => c is { Title: "Test Track 1", Artwork: not null });
        var first = _media.Current!;

        Assert.True(await _media.NextAsync());
        await Until(player, c => c is { Title: "Test Track 2", Artwork: not null } && c.Artwork.Hash != first.Artwork!.Hash);
        Assert.True(player.Has("COMMAND Next"), player.Output);
        Assert.NotEqual(first.TrackKey, _media.Current!.TrackKey);
        Assert.Equal(NavigationDirection.Next, _media.Direction);

        Assert.True(await _media.PreviousAsync());
        await Until(player, c => c?.Title == "Test Track 1" && c.Artwork?.Hash == first.Artwork!.Hash);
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
        await Until(player, c => c is { Title: "Test Track 1", Artwork: not null });
        var mixed = new ConcurrentQueue<string>();
        _media.Changed += () =>
        {
            if (_media.Current is { } c && c.Title?.Split(' ')[^1] != c.Artist?.Split(' ')[^1]) mixed.Enqueue($"{c.Title} by {c.Artist}");
        };
        player.Send("rapid");
        await Until(player, c => c is { Title: "Test Track 30", Artwork: not null });
        var hash = _media.Current!.Artwork!.Hash;
        await Task.Delay(1000);
        Assert.Equal(("Test Track 30", hash), (_media.Current!.Title, _media.Current.Artwork!.Hash));
        Assert.Empty(mixed);
    }

    [Fact]
    public async Task Probe_lost_pictures()
    {
        var folder = Environment.GetEnvironmentVariable("ISLAND_MEDIA_LOGS")!;
        var output = Path.Combine(folder, "lost.txt");
        var kept = await global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        async Task<string> Look(string how, global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager manager)
        {
            try
            {
                var session = manager.GetSessions().First(s => s.SourceAppUserModelId == TestPlayer.AppId);
                var p = await session.TryGetMediaPropertiesAsync();
                if (p?.Thumbnail is not { } picture) return $"{how}: '{p?.Title}' no picture";
                using var stream = await picture.OpenReadAsync();
                return $"{how}: '{p.Title}' picture of {stream.Size}";
            }
            catch (Exception e) { return $"{how}: {e.GetType().Name} {e.HResult:X}"; }
        }
        using var player = new TestPlayer("--tracks 12 --exit-after 100000");
        await Until(player, c => c is { Title: "Test Track 1" });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int bursts = 0, lost = 0, track = 1;
        while (watch.Elapsed.TotalMinutes < 15)
        {
            _log.Lines.Clear();
            bursts++;
            player.Send("rapid");
            track = (track - 1 + 11) % 12 + 1;
            var title = $"Test Track {track}";
            await Until(player, c => c?.Title == title);
            var since = System.Diagnostics.Stopwatch.StartNew();
            while (_media.Current is not { Artwork: not null } && since.Elapsed.TotalSeconds < 4) await Task.Delay(50);
            await Task.Delay(300);
            if (_media.Current is { Artwork: not null } now && now.Title == title) continue;
            lost++;
            File.AppendAllLines(output, [$"burst {bursts}, {title}, {_media.Current?.Title}", .. _log.Lines.TakeLast(12),
                "  " + await Look("the manager the test kept", kept),
                "  " + await Look("a new manager", await global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync())]);
            await Task.Delay(6000);
            File.AppendAllLines(output, ["  10 s later: " + await Look("a new manager", await global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync()), $"  ISLAND then: artwork {_media.Current?.Artwork is not null}"]);
        }
        File.AppendAllLines(output, [$"{bursts} bursts, {lost} without a picture"]);
    }

    [Fact]
    public async Task Gap_between_tracks_never_shows_as_missing()
    {
        using var player = new TestPlayer("--gap --tracks 4");
        await Until(player, c => c is { Title: "Test Track 1" });
        var blanks = new ConcurrentQueue<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _media.Changed += () => { if (_media.Current is not { Title: not null } c) blanks.Enqueue($"{clock.ElapsedMilliseconds} ms: {_media.Current?.ToString() ?? "no session"}"); };
        player.Send("next");
        await Until(player, c => c is { Title: "Test Track 2" });
        Assert.True(blanks.IsEmpty, $"{Environment.TickCount64 % 1000000} blank: {string.Join(" | ", blanks)}\n{Describe(player)}");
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
