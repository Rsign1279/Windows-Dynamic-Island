using System.Globalization;
using Island.Core.Agents;

namespace Island.Core.Tests.Agents;

public class AgentFormatTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static AgentSession Session(AgentState state, string? activity = null) => new()
    {
        Provider = AgentProvider.ClaudeCode, SessionId = "s", State = state, Activity = activity, StartedAt = Now.AddMinutes(-3), LastUpdate = Now.AddMinutes(-2),
    };

    [Theory]
    [InlineData(-5, "0s")]
    [InlineData(59.9, "59s")]
    [InlineData(60, "1m")]
    [InlineData(3599, "59m")]
    [InlineData(3660, "1h 1m")]
    [InlineData(90000, "1d 1h")]
    public void Durations(double seconds, string expected) => Assert.Equal(expected, AgentFormat.Duration(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Working_shows_running_time_and_the_rest_the_age_of_the_news()
    {
        Assert.Equal("3m", AgentFormat.Time(Session(AgentState.Thinking), Now));
        Assert.Equal("2m ago", AgentFormat.Time(Session(AgentState.Completed), Now));
        Assert.Equal("just now", AgentFormat.Time(Session(AgentState.Idle) with { LastUpdate = Now }, Now));
    }

    [Theory]
    [InlineData(null, null, null, null)]
    [InlineData(999L, null, null, "999 tokens in")]
    [InlineData(15_500L, 1_200L, 0.0123, "15.5K tokens in · 1.2K out · $0.01")]
    [InlineData(999_600L, null, 0.001, "1M tokens in · <$0.01")]
    [InlineData(null, null, 0.0, "$0.00")]
    public void Shows_only_what_was_reported(long? input, long? output, double? cost, string? expected) =>
        Assert.Equal(expected, AgentFormat.Usage(Session(AgentState.Idle) with { InputTokens = input, OutputTokens = output, CostUsd = (decimal?)cost }, CultureInfo.InvariantCulture));

    [Fact]
    public void Summary_puts_the_user_first()
    {
        AgentSession thinking = Session(AgentState.Thinking), waiting = Session(AgentState.WaitingForInput), done = Session(AgentState.Completed);
        Assert.Equal("No agents working", AgentFormat.Summary([done], 0));
        Assert.Equal("Editing a.cs", AgentFormat.Summary([Session(AgentState.EditingFiles, "Editing a.cs"), done], 0));
        Assert.Equal("2 agents working", AgentFormat.Summary([thinking, thinking], 0));
        Assert.Equal("1 agent waiting for you", AgentFormat.Summary([thinking, waiting], 0));
        Assert.Equal("2 approvals waiting", AgentFormat.Summary([thinking, waiting], 2));
    }

    [Fact]
    public void Every_state_and_provider_has_words()
    {
        Assert.All(Enum.GetValues<AgentState>(), s => Assert.NotEqual("", AgentFormat.State(s)));
        Assert.Equal("Failed: rate limit", AgentFormat.Status(Session(AgentState.Failed) with { Error = "rate limit" }));
        Assert.All(Enum.GetValues<AgentProvider>().Except([AgentProvider.Unknown]), p => Assert.NotEqual("Agent", AgentFormat.Name(p)));
    }
}
