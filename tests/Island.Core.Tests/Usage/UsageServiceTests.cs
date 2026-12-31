using System.Text;
using Island.Core.Platform;
using Island.Core.Usage;

namespace Island.Core.Tests.Usage;

public sealed class UsageServiceTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 30, 15, 0, 0, TimeSpan.Zero);
    private readonly TempFolder _dir = new();
    private readonly FakeTime _time = new(Start);
    private readonly FakeSettings _settings = new();
    private readonly List<int> _crossed = [];
    public void Dispose() => _dir.Dispose();

    private UsageService Create(params IUsageProvider[] providers) => Create(TimeSpan.FromSeconds(30), providers);

    private UsageService Create(TimeSpan timeout, params IUsageProvider[] providers)
    {
        var service = new UsageService(providers, _settings, _dir.Path, NullLog.Instance, _time, timeout);
        service.ThresholdCrossed += (_, _, threshold) => _crossed.Add(threshold);
        return service;
    }

    private FakeProvider Sequence(params (double Percent, DateTimeOffset? Resets)[] readings) => new("p", n =>
    {
        var (percent, resets) = readings[Math.Min(n, readings.Length) - 1];
        return Task.FromResult(FakeProvider.Snapshot("p", _time.Now, percent, resets));
    });

    private FakeProvider Failing(Func<int, bool> ok) => new("p", n =>
        Task.FromResult(FakeProvider.Snapshot("p", _time.Now, 40, Start.AddDays(3), ok(n) ? ProviderStatus.Ok : ProviderStatus.Offline)));

    [Fact]
    public async Task A_broken_or_hanging_provider_does_not_affect_the_others()
    {
        var hangs = new FakeProvider("hangs", _ => new TaskCompletionSource<UsageSnapshot>().Task);
        var throws = new FakeProvider("throws", _ => throw new InvalidOperationException("secret detail"));
        using var service = Create(TimeSpan.FromMilliseconds(300), throws, hangs, Sequence((10, null)));
        await service.RefreshAsync();
        Assert.Equal([ProviderStatus.Error, ProviderStatus.Error, ProviderStatus.Ok], service.Snapshots.Select(s => s.Status));
        Assert.DoesNotContain(service.Snapshots, s => s.Message?.Contains("secret") == true);
        await service.RefreshAsync();
        Assert.Equal(1, hangs.Calls); // never two at once
    }

    [Fact]
    public async Task Keeps_the_last_good_reading_and_calls_it_stale()
    {
        using var service = Create(Failing(n => n == 1));
        await service.RefreshAsync();
        _time.Now += TimeSpan.FromMinutes(5);
        await service.RefreshAsync();
        var snapshot = Assert.Single(service.Snapshots);
        Assert.Equal((ProviderStatus.Offline, Start, 40), (snapshot.Status, snapshot.AsOf, snapshot.Metrics[0].UsedPercent));
        Assert.Equal("Stale", UsageFormat.State(snapshot, _time.Now));
    }

    [Fact]
    public async Task Backs_off_exponentially_and_recovers()
    {
        var provider = Failing(n => n > 4);
        using var service = Create(provider);
        var waits = new List<double>();
        for (int i = 0; i < 5; i++)
        {
            await service.RefreshDueAsync(default);
            waits.Add(service.NextDelay().TotalMinutes);
            _time.Now += service.NextDelay();
        }
        Assert.Equal([10, 20, 40, 60, 5], waits);
        Assert.Equal(5, provider.Calls);
    }

    [Fact]
    public async Task Reads_nothing_between_scheduled_refreshes_while_off_screen()
    {
        var provider = Sequence((10, null));
        using var service = Create(provider);
        await service.RefreshDueAsync(default);
        _time.Now += TimeSpan.FromMinutes(4);
        service.NotifySourceChanged("p");
        await service.RefreshDueAsync(default);
        Assert.Equal(1, provider.Calls);

        service.IsForeground = true; // the reading is four minutes old, so opening the panel renews it
        await service.RefreshDueAsync(default);
        Assert.Equal(2, provider.Calls);
        service.NotifySourceChanged("p");
        await service.RefreshDueAsync(default);
        Assert.Equal(2, provider.Calls);
        _time.Now += TimeSpan.FromSeconds(3);
        await service.RefreshDueAsync(default);
        Assert.Equal(3, provider.Calls);
    }

    [Fact]
    public async Task A_changed_file_wakes_the_loop_while_on_screen()
    {
        var state = Path.Combine(_dir.Path, "state");
        var file = _dir.File("claude/projects/p/s.jsonl", "");
        var claude = new ClaudeUsageProvider(state, NullLog.Instance, null, Path.Combine(_dir.Path, "claude"));
        using var service = new UsageService([claude], _settings, state, NullLog.Instance);
        service.Start();
        service.IsForeground = true;
        var seen = new TaskCompletionSource();
        service.Changed += () => { if (service.Snapshots.Any(s => s.Metrics.Any(m => m.Value == 3))) seen.TrySetResult(); };
        await Task.Delay(500);
        File.AppendAllText(file, $$$"""{"type":"assistant","timestamp":"{{{DateTimeOffset.UtcNow:O}}}","requestId":"r","message":{"id":"m","usage":{"input_tokens":1,"output_tokens":2} } }""" + "\n");
        await seen.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task Warns_once_per_threshold_and_window()
    {
        var reset = Start.AddHours(2);
        using var service = Create(Sequence((50, reset), (76, reset), (80, reset.AddSeconds(2)), (91, reset), (91, reset), (78, Start.AddHours(7))));
        for (int i = 0; i < 6; i++) await service.RefreshAsync();
        Assert.Equal([75, 90, 75], _crossed);
    }

    [Fact]
    public async Task A_jump_past_two_thresholds_warns_once_and_a_restart_does_not_repeat_it()
    {
        using (var service = Create(Sequence((95, Start.AddHours(2))))) await service.RefreshAsync();
        using (var service = Create(Sequence((96, Start.AddHours(2))))) await service.RefreshAsync();
        Assert.Equal([90], _crossed);
    }

    [Fact]
    public async Task Without_a_reset_time_hovering_around_a_threshold_warns_once()
    {
        using var service = Create(Sequence((76, null), (74, null), (76, null), (20, null), (77, null)));
        for (int i = 0; i < 5; i++) await service.RefreshAsync();
        Assert.Equal([75, 75], _crossed);
    }

    [Fact]
    public async Task A_percentage_disappears_the_moment_its_window_resets()
    {
        using var service = Create(Sequence((80, Start.AddMinutes(3))));
        int changes = 0;
        service.Changed += () => changes++;
        await service.RefreshDueAsync(default);
        Assert.Equal(TimeSpan.FromMinutes(3), service.NextDelay()); // sooner than the five-minute refresh
        _time.Now += TimeSpan.FromMinutes(3);
        var metric = service.Snapshots[0].Metrics[0];
        Assert.Equal((null, MetricConfidence.Unavailable), (metric.UsedPercent, metric.Confidence));
        await service.RefreshDueAsync(default);
        Assert.Equal(2, changes);
        Assert.True(service.NextDelay() > TimeSpan.FromMinutes(1)); // an expired window must not spin the loop
    }

    [Fact]
    public async Task Turned_off_providers_are_neither_read_nor_shown()
    {
        var provider = Sequence((95, null));
        _settings.Update(s => s with { DisabledUsageProviders = ["p"] });
        using var service = Create(provider);
        await service.RefreshAsync();
        await service.RefreshDueAsync(default);
        Assert.Equal(0, provider.Calls);
        Assert.Empty(service.Snapshots);
        _settings.Update(s => s with { DisabledUsageProviders = [] });
        await service.RefreshDueAsync(default);
        Assert.Single(service.Snapshots);
    }

    [Fact]
    public async Task A_pushed_status_line_updates_and_warns_without_a_refresh()
    {
        var claude = new ClaudeUsageProvider(_dir.Path, NullLog.Instance, _time, Path.Combine(_dir.Path, "claude"));
        using var service = Create(claude);
        service.Changed += () => throw new InvalidOperationException("a listener's bug");
        claude.IngestStatusLine(Encoding.UTF8.GetBytes($$$"""{"session_id":"s","rate_limits":{"five_hour":{"used_percentage":92,"resets_at":{{{Start.AddHours(1).ToUnixTimeSeconds()}}} } } }"""));
        Assert.Equal(92, service.Snapshots.Single().Metrics[0].UsedPercent);
        Assert.Equal([90], _crossed);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Removing_a_key_removes_its_readings()
    {
        var keys = new FakeCredentials();
        var http = new HttpClient(new FakeHttp(_ => FakeHttp.Json("""{"data":{"limit":10,"limit_remaining":5,"limit_reset":null,"usage_daily":1}}""")));
        using var service = Create(new OpenRouterUsageProvider(http, keys, _time, NullLog.Instance));
        await service.SetKeyAsync("openrouter", "sk-or-v1-secret");
        Assert.Equal(50, service.Snapshots.Single().Metrics[0].UsedPercent);
        await service.SetKeyAsync("openrouter", null);
        Assert.Equal(ProviderStatus.AuthenticationRequired, service.Snapshots.Single().Status);
        Assert.Empty(service.Snapshots.Single().Metrics);
        Assert.Empty(keys.Items);
    }

    [Fact]
    public async Task Setting_the_clock_back_does_not_stop_the_refreshes()
    {
        var provider = Sequence((10, null));
        using var service = Create(provider);
        await service.RefreshDueAsync(default);
        _time.Now -= TimeSpan.FromDays(1);
        Assert.InRange(service.NextDelay(), TimeSpan.Zero, TimeSpan.FromSeconds(1));
        await service.RefreshDueAsync(default);
        Assert.Equal(2, provider.Calls);
        await service.RefreshDueAsync(default);
        Assert.Equal(2, provider.Calls);
    }

    [Fact]
    public async Task Opening_after_the_clock_was_set_back_reads_again()
    {
        var provider = Sequence((10, null));
        using var service = Create(provider);
        await service.RefreshDueAsync(default);
        _time.Now -= TimeSpan.FromMinutes(1); // too little to look like a clock change by itself
        service.IsForeground = true;
        await service.RefreshDueAsync(default);
        Assert.Equal(2, provider.Calls);
    }

    [Fact]
    public async Task A_damaged_alert_file_does_not_stop_the_refreshes()
    {
        _dir.File("usage-alerts.json", """{ "p/w": null, "other/w": null }""");
        using var service = Create(Sequence((95, Start.AddHours(2))));
        await service.RefreshAsync();
        Assert.Single(service.Snapshots);
        Assert.Single(_crossed);
    }
}
