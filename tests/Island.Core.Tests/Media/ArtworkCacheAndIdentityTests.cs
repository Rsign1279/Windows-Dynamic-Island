using Island.Core.Media;

namespace Island.Core.Tests.Media;

public class ArtworkCacheAndIdentityTests
{
    private static Artwork Art(string hash, int size = 10) => new(new byte[size], hash, Palette.Neutral);

    [Fact]
    public void Evicts_the_least_recently_used()
    {
        var cache = new ArtworkCache(maxItems: 2);
        cache.Add(Art("a")); cache.Add(Art("b"));
        Assert.NotNull(cache.Get("a"));
        cache.Add(Art("c"));
        Assert.Null(cache.Get("b"));
        Assert.NotNull(cache.Get("a"));
        Assert.NotNull(cache.Get("c"));
    }

    [Fact]
    public void Is_bounded_by_bytes_and_ignores_oversized_items()
    {
        var cache = new ArtworkCache(maxItems: 100, maxBytes: 100);
        for (var i = 0; i < 50; i++) cache.Add(Art("k" + i, 30));
        Assert.Equal(3, cache.Count);
        cache.Add(Art("huge", 101));
        Assert.Equal(3, cache.Count);
        cache.Add(Art("k49", 30));
        Assert.Equal(3, cache.Count);
    }

    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "SpotifyMusic")]
    [InlineData("MSEdge", "Microsoft Edge")]
    [InlineData("308046B0AF4A39CB", "Firefox")]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\VideoLAN\VLC\vlc.exe", "Vlc")]
    [InlineData("", "Unknown app")]
    [InlineData("!", "Unknown app")]
    [InlineData("...", "...")]
    public void Names_fall_back_to_something_readable(string id, string name) => Assert.Equal(name, AppIdentity.FallbackName(id));

    [Theory]
    [InlineData("Spotify.exe", "spotify.exe", true)]
    [InlineData("Chrome", "chrome.exe", true)]
    [InlineData("308046B0AF4A39CB", "firefox.exe", true)]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\VideoLAN\VLC\vlc.exe", "vlc.exe", true)]
    [InlineData("com.squirrel.TIDAL.TIDAL", "TIDAL.exe", true)]
    [InlineData("Spotify.exe", "SpotifyHelper.exe", false)]
    [InlineData("NotSpotify", "Spotify.exe", false)]
    [InlineData("", "", false)]
    public void Matches_executables(string id, string exe, bool match) => Assert.Equal(match, AppIdentity.MatchesExecutable(id, exe));

    [Fact]
    public void Session_ids_round_trip()
    {
        Assert.Equal("Chrome", AppIdentity.SessionId("Chrome", 1));
        foreach (var n in (int[])[1, 2, 12]) Assert.Equal("Chrome", AppIdentity.AppIdOf(AppIdentity.SessionId("Chrome", n)));
        Assert.Equal("a#b", AppIdentity.AppIdOf("a#b"));
        Assert.Equal("", AppIdentity.AppIdOf(""));
    }

    [Theory]
    [InlineData("Spotify.exe", true)]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\VideoLAN\VLC\vlc.exe", true)]
    [InlineData(@"..\..\C", false)]
    [InlineData("http://x", false)]
    [InlineData("a\nb", false)]
    [InlineData("", false)]
    public void Only_plain_ids_reach_the_shell(string id, bool safe) => Assert.Equal(safe, AppIdentity.IsSafeForShell(id));
}
