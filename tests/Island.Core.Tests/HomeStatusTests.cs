using Island.Core.Activities;
using Island.Core.Agents;
using Island.Core.Media;

namespace Island.Core.Tests;

public class HomeStatusTests
{
    private static AgentSession Agent(AgentState state) => new()
    {
        Provider = AgentProvider.ClaudeCode, SessionId = "s", State = state, StartedAt = default, LastUpdate = default,
    };

    private static MediaSnapshot Track(string? title, PlaybackState state = PlaybackState.Playing) =>
        new("id", "Spotify", "key", title, null, null, state, MediaCommands.None, null, null, default, 1, null);

    [Fact]
    public void Nothing_going_on_says_so() =>
        Assert.Equal(new HomeStatus("Nothing active", ActivityKind.None, false), HomeStatus.From(null, [], 0, 0));

    [Fact]
    public void Approvals_outrank_everything()
    {
        var status = HomeStatus.From(Track("Song"), [Agent(AgentState.Thinking)], 2, 3);
        Assert.Equal(new HomeStatus("2 approvals waiting", ActivityKind.Agents, true), status);
    }

    [Theory]
    [InlineData(AgentState.WaitingForInput, "1 agent waiting for you")]
    [InlineData(AgentState.Blocked, "1 agent waiting for you")]
    [InlineData(AgentState.RunningTests, "1 agent working")]
    [InlineData(AgentState.Idle, "Nothing active")]
    [InlineData(AgentState.Completed, "Nothing active")]
    [InlineData(AgentState.Disconnected, "Nothing active")]
    [InlineData(AgentState.Unknown, "Nothing active")]
    public void Agent_states_are_not_overstated(AgentState state, string expected) =>
        Assert.Equal(expected, HomeStatus.From(null, [Agent(state)], 0, 0).Text);

    [Fact]
    public void Paused_media_is_not_playing() =>
        Assert.Equal("1 item on the shelf", HomeStatus.From(Track("Song", PlaybackState.Paused), [], 0, 1).Text);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r\n\t ")]
    public void Missing_title_falls_back_to_the_app(string? title) =>
        Assert.Equal("Playing in Spotify", HomeStatus.From(Track(title), [], 0, 0).Text);

    [Fact]
    public void Hostile_titles_stay_one_short_line()
    {
        var text = HomeStatus.From(Track("a\nb" + new string('x', 56) + "😀" + new string('y', 10_000)), [], 0, 0).Text;
        Assert.DoesNotContain('\n', text);
        Assert.True(text.Length <= "Playing ".Length + 61);
        Assert.False(char.IsHighSurrogate(text[^2]));
    }
}
