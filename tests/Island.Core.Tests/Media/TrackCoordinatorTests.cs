using Island.Core.Media;

namespace Island.Core.Tests.Media;

public class TrackCoordinatorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly TrackCoordinator _c = new();
    private DateTimeOffset _now = T0;

    private static SessionReport Report(string? title, string? artist = "Artist", string? album = null, string session = "app",
        PlaybackState state = PlaybackState.Playing, double? position = null, DateTimeOffset? at = null, double? duration = 200) =>
        new(session, "App", title, artist, album, state, MediaCommands.Next | MediaCommands.Previous,
            position is { } p ? TimeSpan.FromSeconds(p) : null, duration is { } d ? TimeSpan.FromSeconds(d) : null, at ?? T0, 1);

    private static Artwork Art(string hash) => new([1], hash, Palette.Neutral);
    private void After(double ms) { _now += TimeSpan.FromMilliseconds(ms); _c.Tick(_now); }

    private void Show(string title, string? art = null)
    {
        _c.Update(Report(title), _now);
        _c.SetArtwork(_c.LatestKey!, art is null ? null : Art(art), _now);
        After(500);
        Assert.Equal(title, _c.Current?.Title);
    }

    [Fact]
    public void New_track_and_its_artwork_appear_together()
    {
        Show("One", "a");
        _c.Update(Report("Two"), _now);
        Assert.Equal("One", _c.Current!.Title);
        After(40);
        _c.SetArtwork(_c.LatestKey!, Art("b"), _now);
        Assert.Equal(("Two", "b"), (_c.Current!.Title, _c.Current.Artwork!.Hash));
        Assert.Null(_c.Deadline);
    }

    [Fact]
    public void Slow_artwork_does_not_hold_the_track_back_and_updates_in_place()
    {
        Show("One", "a");
        _c.Update(Report("Two"), _now);
        Assert.Equal(_now + TrackCoordinator.ArtworkWait, _c.Deadline);
        After(TrackCoordinator.ArtworkWait.TotalMilliseconds);
        Assert.Equal("Two", _c.Current!.Title);
        Assert.Null(_c.Current.Artwork);
        var key = _c.Current.TrackKey;
        After(900);
        Assert.True(_c.SetArtwork(key, Art("b"), _now));
        Assert.Equal((key, "b"), (_c.Current.TrackKey, _c.Current.Artwork!.Hash));
    }

    [Fact]
    public void Late_artwork_of_an_earlier_track_is_discarded()
    {
        _c.Update(Report("One"), _now);
        var first = _c.LatestKey!;
        After(300);
        _c.Update(Report("Two"), _now);
        After(300);
        Assert.False(_c.SetArtwork(first, Art("a"), _now));
        Assert.Null(_c.Current!.Artwork);
    }

    [Fact]
    public void Previous_picture_repeated_with_the_new_title_is_not_trusted_at_once()
    {
        Show("One", "a");
        _c.Update(Report("Two"), _now);
        _c.SetArtwork(_c.LatestKey!, Art("a"), _now);
        Assert.Equal("One", _c.Current!.Title);
        After(50);
        _c.SetArtwork(_c.LatestKey!, Art("b"), _now);
        Assert.Equal(("Two", "b"), (_c.Current!.Title, _c.Current.Artwork!.Hash));
        // Same album: the picture really is the same.
        _c.Update(Report("Three"), _now);
        _c.SetArtwork(_c.LatestKey!, Art("b"), _now);
        After(200);
        Assert.Equal(("Three", "b"), (_c.Current!.Title, _c.Current.Artwork!.Hash));
    }

    [Fact]
    public void Blank_metadata_between_tracks_never_shows()
    {
        Show("One", "a");
        _c.Update(Report(null, null), _now);
        _c.Update(Report("", "  "), _now);
        After(600);
        Assert.Equal("One", _c.Current!.Title);
        _c.Update(Report("Two"), _now);
        _c.SetArtwork(_c.LatestKey!, Art("b"), _now);
        Assert.Equal("Two", _c.Current!.Title);
        After(5000);
        Assert.Equal("Two", _c.Current!.Title);
    }

    [Fact]
    public void Lasting_blank_metadata_is_shown_as_missing()
    {
        Show("One", "a");
        _c.Update(Report(null, null), _now);
        After(TrackCoordinator.BlankGrace.TotalMilliseconds);
        Assert.NotNull(_c.Current);
        Assert.Null(_c.Current.Title);
        Assert.Null(_c.Current.Artwork);
        Assert.Null(_c.Deadline);
    }

    [Fact]
    public void A_slightly_older_time_does_not_show_the_gap_early()
    {
        Show("One", "a");
        _c.Update(Report(null, null), _now);
        _c.Tick(_now - TimeSpan.FromMilliseconds(20)); // taken before the report was read
        Assert.Equal("One", _c.Current!.Title);
    }

    [Fact]
    public void Details_that_arrive_later_do_not_change_the_track()
    {
        _c.Update(Report("One", null), _now);
        After(300);
        var key = _c.Current!.TrackKey;
        _c.Update(Report("One", "Artist", "Album"), _now);
        _c.Update(Report("One", "Artist"), _now);
        Assert.Equal((key, "Artist", "Album"), (_c.Current!.TrackKey, _c.Current.Artist, _c.Current.Album));
        _c.Update(Report("One", "Someone else"), _now);
        After(300);
        Assert.NotEqual(key, _c.Current!.TrackKey);
    }

    [Fact]
    public void Burst_of_skips_is_coalesced_and_ends_on_the_last_track()
    {
        Show("0");
        var shown = new List<string>();
        for (var i = 1; i <= 20; i++)
        {
            _c.NoteCommand(NavigationDirection.Next, _now);
            _c.Update(Report(i.ToString()), _now);
            _c.SetArtwork(_c.LatestKey!, Art("art" + i), _now);
            if (shown.LastOrDefault() != _c.Current!.Title) shown.Add(_c.Current.Title!);
            After(30);
        }
        After(300);
        Assert.Equal("20", _c.Current!.Title);
        Assert.Equal("art20", _c.Current.Artwork!.Hash);
        Assert.InRange(shown.Count, 2, 6);
    }

    [Fact]
    public void Constant_skipping_without_artwork_still_makes_progress()
    {
        Show("0");
        for (var i = 1; i <= 10; i++) { _c.Update(Report(i.ToString()), _now); After(60); }
        Assert.NotEqual("0", _c.Current!.Title);
    }

    [Fact]
    public void Direction_follows_the_command_and_expires()
    {
        Show("One");
        _c.NoteCommand(NavigationDirection.Previous, _now);
        After(200);
        Show("Zero");
        Assert.Equal(NavigationDirection.Previous, _c.Direction);
        After(10_000);
        Show("One");
        Assert.Equal(NavigationDirection.Next, _c.Direction);
    }

    [Fact]
    public void Position_of_the_previous_track_is_not_shown_for_the_new_one()
    {
        _c.Update(Report("One", position: 100), _now);
        After(300);
        Assert.Equal(100, _c.Current!.Position!.Value.TotalSeconds);
        _c.Update(Report("Two", position: 100), _now);
        After(300);
        Assert.Equal("Two", _c.Current!.Title);
        Assert.Null(_c.Current.Position);
        Assert.Null(_c.Current.Duration);
        _c.Update(Report("Two", position: 0, at: _now, duration: 90), _now);
        Assert.Equal((0, 90), (_c.Current!.Position!.Value.TotalSeconds, _c.Current.Duration!.Value.TotalSeconds));
    }

    [Fact]
    public void Timeline_that_arrives_before_the_title_is_kept()
    {
        _c.Update(Report("One", position: 100), _now);
        After(20_000);
        _c.Update(Report("One", position: 0, at: _now, duration: 90), _now);
        _c.Update(Report("Two", position: 0, at: _now, duration: 90), _now);
        After(300);
        Assert.Equal(90, _c.Current!.Duration!.Value.TotalSeconds);
    }

    [Fact]
    public void Seek_holds_until_the_app_reports_a_newer_position()
    {
        _c.Update(Report("One", position: 10), _now);
        After(1000);
        _c.NoteSeek(TimeSpan.FromSeconds(80), _now);
        Assert.Equal(80, _c.Current!.Position!.Value.TotalSeconds);
        After(100);
        _c.Update(Report("One", position: 10), _now);
        Assert.Equal(80, _c.Current!.Position!.Value.TotalSeconds);
        _c.Update(Report("One", position: 81, at: _now), _now);
        Assert.Equal(81, _c.Current!.Position!.Value.TotalSeconds);
    }

    [Fact]
    public void Switching_sessions_with_the_same_title_is_a_new_track()
    {
        Show("One");
        var key = _c.Current!.TrackKey;
        _c.Update(Report("One", session: "other"), _now);
        Assert.Equal("app", _c.Current!.SessionId);
        After(300);
        Assert.Equal("other", _c.Current!.SessionId);
        Assert.NotEqual(key, _c.Current.TrackKey);
    }

    [Fact]
    public void Session_flicker_leaves_the_shown_track_alone()
    {
        Show("One", "a");
        var key = _c.Current!.TrackKey;
        _c.Update(Report("Else", session: "other"), _now);
        After(20);
        _c.Update(Report("One"), _now);
        After(2000);
        Assert.Equal((key, "a"), (_c.Current!.TrackKey, _c.Current.Artwork!.Hash));
    }

    [Fact]
    public void Vanished_session_clears_everything()
    {
        Show("One");
        _c.Update(Report("Two"), _now);
        Assert.True(_c.Update(null, _now));
        Assert.Null(_c.Current);
        Assert.Null(_c.Deadline);
        Assert.Null(_c.LatestKey);
        Assert.False(_c.Tick(_now));
        Assert.False(_c.Update(null, _now));
    }

    [Fact]
    public void Hostile_strings_are_bounded_and_cleaned()
    {
        _c.Update(Report("a\r\n\u202Eb" + new string('x', 100_000), "\0\0"), _now);
        After(300);
        Assert.StartsWith("a b", _c.Current!.Title);
        Assert.True(_c.Current.Title!.Length <= 300);
        Assert.Null(_c.Current.Artist);
    }

    [Fact]
    public void Playback_state_changes_are_immediate_while_a_track_is_pending()
    {
        Show("One");
        _c.Update(Report("Two", state: PlaybackState.Paused), _now);
        Assert.Equal(("One", PlaybackState.Paused), (_c.Current!.Title, _c.Current.State));
    }

    [Fact]
    public void Setting_the_clock_back_does_not_hold_up_the_next_track()
    {
        Show("One", "a");
        _now -= TimeSpan.FromHours(2);
        _c.Update(Report("Two"), _now);
        After(2000);
        Assert.Equal("Two", _c.Current!.Title);
        Assert.Null(_c.Deadline);
    }

    [Fact]
    public void Setting_the_clock_back_during_a_gap_does_not_freeze_the_old_track()
    {
        Show("One", "a");
        _c.Update(Report(null, null), _now);
        _now -= TimeSpan.FromHours(2);
        After(1300);
        Assert.Null(_c.Current!.Title);
    }

    [Fact]
    public void Setting_the_clock_back_forgets_an_unconfirmed_seek_and_an_old_command()
    {
        Show("One");
        _c.NoteSeek(TimeSpan.FromSeconds(90), _now);
        _c.NoteCommand(NavigationDirection.Previous, _now);
        _now -= TimeSpan.FromHours(2);
        _c.Update(Report("One", position: 12, at: _now), _now);
        Assert.Equal(TimeSpan.FromSeconds(12), _c.Current!.Position);
        _c.Update(Report("Two"), _now);
        After(2000);
        Assert.Equal(NavigationDirection.Next, _c.Direction);
    }

    [Fact]
    public void Picture_of_the_previous_track_goes_away_once_the_track_turns_out_to_have_none()
    {
        Show("One", "a");
        _c.Update(Report("Two"), _now);
        _c.SetArtwork(_c.LatestKey!, Art("a"), _now); // the player still reports the old picture
        After(500);
        Assert.Equal("Two", _c.Current!.Title);
        _c.SetArtwork(_c.Current.TrackKey, null, _now);
        Assert.Null(_c.Current.Artwork);
    }

    [Fact]
    public void Picture_shared_by_an_album_survives_a_report_without_one()
    {
        _c.Update(Report("One", album: "Album"), _now);
        _c.SetArtwork(_c.LatestKey!, Art("a"), _now);
        After(500);
        _c.Update(Report("Two", album: "Album"), _now);
        _c.SetArtwork(_c.LatestKey!, Art("a"), _now);
        After(500);
        _c.SetArtwork(_c.Current!.TrackKey, null, _now);
        Assert.Equal(("Two", "a"), (_c.Current.Title, _c.Current.Artwork?.Hash));
    }
}
