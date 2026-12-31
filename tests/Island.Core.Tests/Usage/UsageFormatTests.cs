using System.Globalization;
using Island.Core.Activities;
using Island.Core.Usage;

namespace Island.Core.Tests.Usage;

public sealed class UsageFormatTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 15, 0, 0, TimeSpan.Zero);
    private static UsageMetric Limit(double percent, DateTimeOffset? resets = null) =>
        new("w", "5-hour limit", MetricKind.SubscriptionWindow, MetricConfidence.Verified, percent, ResetsAt: resets);

    [Theory]
    [InlineData(0, "0%")]
    [InlineData(0.4, "<1%")]
    [InlineData(89.99, "89%")]
    [InlineData(99.9, "99%")]
    [InlineData(104.2, "104%")]
    public void Percentages_round_down(double percent, string expected) => Assert.Equal(expected, UsageFormat.Percent(percent));

    [Theory]
    [InlineData(999, "999")]
    [InlineData(1000, "1.0K")]
    [InlineData(999_949, "999.9K")]
    [InlineData(999_950, "1.0M")]
    [InlineData(1_500_000_000, "1.5B")]
    public void Counts_are_short(long n, string expected) => Assert.Equal(expected, UsageFormat.Count(n, CultureInfo.InvariantCulture));

    [Fact]
    public void Resets_are_relative_within_a_day()
    {
        string? At(TimeSpan left) => UsageFormat.Resets(Limit(1, Now + left), Now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture);
        Assert.Equal("Resets in under a minute", At(TimeSpan.FromSeconds(30)));
        Assert.Equal("Resets in 5m", At(TimeSpan.FromMinutes(5)));
        Assert.Equal("Resets in 2h 14m", At(new TimeSpan(2, 14, 30)));
        Assert.Equal("Resets Fri 16:00", At(new TimeSpan(2, 1, 0, 0)));
        Assert.Equal("Resets 29 Jan", At(TimeSpan.FromDays(30)));
        Assert.Null(At(TimeSpan.Zero));
    }

    [Fact]
    public void The_headline_is_the_tightest_limit_that_is_still_valid()
    {
        var snapshot = new UsageSnapshot("p", "P", ProviderStatus.Ok, [Limit(95, Now), Limit(40, Now.AddDays(1)), Limit(60, Now.AddDays(2))], Now, "s");
        Assert.Equal(60, UsageFormat.Headline(UsageFormat.At(snapshot, Now))!.UsedPercent);
    }

    [Fact]
    public void An_old_reading_is_called_stale_in_words()
    {
        var snapshot = new UsageSnapshot("p", "P", ProviderStatus.Ok, [Limit(40)], Now, "s");
        Assert.Equal("Current", UsageFormat.State(snapshot, Now.AddMinutes(59)));
        Assert.Equal("Stale", UsageFormat.State(snapshot, Now.AddMinutes(61)));
    }

    [Fact]
    public void A_warning_is_a_short_usage_activity()
    {
        var metric = Limit(91.7, Now.AddMinutes(65));
        var activity = UsageFormat.Warning(new("claude-code", "Claude Code", ProviderStatus.Ok, [metric], Now, "s"), metric, Now);
        Assert.Equal((ActivityKind.Usage, ActivityPriority.UsageWarning, IslandSize.Peek), (activity.Kind, activity.Priority, activity.PreferredSize));
        Assert.Equal("Claude Code at 91%", activity.Title);
        Assert.Equal("5-hour limit · Resets in 1h 5m", activity.Detail);
        Assert.NotNull(activity.Lifetime);
    }

    [Fact]
    public void A_reading_from_the_future_is_not_current()
    {
        var now = new DateTimeOffset(2026, 12, 30, 15, 0, 0, TimeSpan.Zero);
        UsageSnapshot Read(TimeSpan ahead) => FakeProvider.Snapshot("p", now + ahead, 40, null);
        Assert.Equal(("Current", "Updated just now"), (UsageFormat.State(Read(TimeSpan.FromSeconds(30)), now), UsageFormat.Updated(Read(TimeSpan.FromSeconds(30)), now)));
        Assert.Equal(("Stale", null), (UsageFormat.State(Read(TimeSpan.FromHours(5)), now), UsageFormat.Updated(Read(TimeSpan.FromHours(5)), now)));
    }
}
