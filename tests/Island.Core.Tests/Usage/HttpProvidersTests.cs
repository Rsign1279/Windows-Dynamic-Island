using System.Net;
using System.Net.Http.Headers;
using Island.Core.Platform;
using Island.Core.Usage;

namespace Island.Core.Tests.Usage;

public sealed class HttpProvidersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 15, 0, 0, TimeSpan.Zero); // a Wednesday
    private readonly FakeTime _time = new(Now);
    private readonly FakeCredentials _keys = new();

    /// <summary>
    /// Fields of GetCurrentKeyData in OpenRouterTeam/typescript-sdk src/models/operations/getcurrentkey.ts (edf40f0);
    /// values follow the example at https://openrouter.ai/docs/api/api-reference/api-keys/get-current-key.
    /// </summary>
    private static string OpenRouterKey(string limit = "100", string remaining = "74.5", string reset = "\"monthly\"") =>
        $$$"""{"data":{"label":"sk-or-v1-au7...890","limit":{{{limit}}},"limit_remaining":{{{remaining}}},"limit_reset":{{{reset}}},"include_byok_in_limit":false,"usage":25.5,"usage_daily":1.25,"usage_weekly":10,"usage_monthly":25.5,"byok_usage":17.38,"is_free_tier":false,"is_management_key":false,"rate_limit":{"interval":"1h","note":"deprecated","requests":-1} } }""";

    private (OpenRouterUsageProvider, FakeHttp) OpenRouter(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var http = new FakeHttp(respond);
        return (new(new HttpClient(http), _keys, _time, NullLog.Instance), http);
    }

    [Fact]
    public async Task OpenRouter_reports_the_key_limit_and_spending()
    {
        var (provider, http) = OpenRouter(_ => FakeHttp.Json(OpenRouterKey()));
        provider.SetKey("  sk-or-v1-secret \n");
        var snapshot = await provider.FetchAsync(default);
        var limit = snapshot.Metrics.Single(m => m.Id == "limit");
        Assert.Equal((25.5, 25.5m, new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)), (limit.UsedPercent!.Value, limit.Value!.Value, limit.ResetsAt!.Value));
        Assert.Equal(1.25m, snapshot.Metrics.Single(m => m.Id == "usage_daily").Value);
        var request = Assert.Single(http.Requests);
        Assert.Equal("https://openrouter.ai/api/v1/key", request.RequestUri!.ToString());
        Assert.Equal("Bearer sk-or-v1-secret", request.Headers.Authorization!.ToString());
    }

    [Theory]
    [InlineData("daily", "2026-12-31")]
    [InlineData("weekly", "2027-01-04")]
    [InlineData("monthly", "2027-01-01")]
    public async Task OpenRouter_limits_reset_at_midnight_utc(string period, string expected)
    {
        var (provider, _) = OpenRouter(_ => FakeHttp.Json(OpenRouterKey(reset: $"\"{period}\"")));
        provider.SetKey("sk-or-v1-secret");
        Assert.Equal(DateTimeOffset.Parse(expected + "T00:00:00Z"), (await provider.FetchAsync(default)).Metrics[0].ResetsAt);
    }

    [Fact]
    public async Task OpenRouter_without_a_limit_has_no_percentage()
    {
        var (provider, _) = OpenRouter(_ => FakeHttp.Json(OpenRouterKey("null", "null", "null")));
        provider.SetKey("sk-or-v1-secret");
        Assert.All((await provider.FetchAsync(default)).Metrics, m => Assert.Null(m.UsedPercent));
    }

    [Fact]
    public async Task Without_a_key_nothing_is_sent()
    {
        var (provider, http) = OpenRouter(_ => throw new InvalidOperationException());
        Assert.Equal(ProviderStatus.AuthenticationRequired, (await provider.FetchAsync(default)).Status);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task Retry_after_is_honored_even_for_a_manual_refresh_but_not_for_a_new_key()
    {
        bool limited = true;
        var (provider, http) = OpenRouter(_ =>
        {
            if (!limited) return FakeHttp.Json(OpenRouterKey());
            var response = FakeHttp.Json("{}", HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(10));
            return response;
        });
        provider.SetKey("sk-or-v1-secret");
        Assert.Equal(ProviderStatus.RateLimited, (await provider.FetchAsync(default)).Status);
        limited = false;
        _time.Now += TimeSpan.FromMinutes(9);
        Assert.Equal(ProviderStatus.RateLimited, (await provider.FetchAsync(default)).Status);
        Assert.Single(http.Requests);
        provider.SetKey("sk-or-v1-another");
        Assert.Equal(ProviderStatus.Ok, (await provider.FetchAsync(default)).Status);
        provider.SetKey("sk-or-v1-secret");
        _time.Now += TimeSpan.FromMinutes(2);
        Assert.Equal(ProviderStatus.Ok, (await provider.FetchAsync(default)).Status);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, ProviderStatus.AuthenticationRequired)]
    [InlineData(HttpStatusCode.InternalServerError, ProviderStatus.Error)]
    [InlineData(HttpStatusCode.Found, ProviderStatus.Error)]
    public async Task Failures_become_a_status_without_leaking_the_answer(HttpStatusCode code, ProviderStatus expected)
    {
        var (provider, _) = OpenRouter(_ => FakeHttp.Json("internal detail sk-or-v1-secret", code));
        provider.SetKey("sk-or-v1-secret");
        var snapshot = await provider.FetchAsync(default);
        Assert.Equal(expected, snapshot.Status);
        Assert.DoesNotContain("secret", snapshot.Message);
    }

    [Fact]
    public async Task Offline_and_unexpected_answers_are_told_apart()
    {
        var (offline, _) = OpenRouter(_ => throw new HttpRequestException("no network"));
        offline.SetKey("sk-or-v1-secret");
        Assert.Equal(ProviderStatus.Offline, (await offline.FetchAsync(default)).Status);
        foreach (var body in new[] { "", "<html>", "[]", "{}", """{"data":{}}""", """{"data":{"usage_daily":"1"}}""" })
        {
            var (odd, _) = OpenRouter(_ => FakeHttp.Json(body));
            Assert.Equal(ProviderStatus.Error, (await odd.FetchAsync(default)).Status);
        }
    }

    [Fact]
    public async Task An_endless_answer_is_cut_off()
    {
        var body = new EndlessStream();
        var (provider, _) = OpenRouter(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) });
        provider.SetKey("sk-or-v1-secret");
        Assert.Equal(ProviderStatus.Error, (await provider.FetchAsync(default)).Status);
        Assert.InRange(body.Served, 1, 3 * 1024 * 1024);
    }

    private sealed class EndlessStream : Stream
    {
        public long Served;
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Served > 64 * 1024 * 1024) throw new InvalidOperationException("Read far more than any answer holds.");
            buffer.AsSpan(offset, count).Fill((byte)' ');
            Served += count;
            return count;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("short")]
    [InlineData("sk-or-v1-with space")]
    [InlineData("sk-or-v1-line\r\nHost: evil")]
    [InlineData("sk-or-v1-ключ")]
    public void Text_that_cannot_be_a_key_is_refused_without_repeating_it(string text)
    {
        var (provider, _) = OpenRouter(_ => throw new InvalidOperationException());
        var error = Assert.Throws<ArgumentException>(() => provider.SetKey(text));
        Assert.DoesNotContain(text, error.Message);
        Assert.False(provider.HasKey);
    }

    /// <summary>
    /// The example and schema at https://docs.github.com/en/rest/billing/usage, taken from github/docs
    /// src/rest/data/fpt-2022-11-28/billing.json (4810584), with a second item added.
    /// </summary>
    private const string CopilotReport = """
        {"timePeriod":{"year":2026,"month":12},"user":"monalisa","usageItems":[
          {"product":"Copilot AI Credits","sku":"AI Credit","model":"GPT-5","unitType":"ai-credits","pricePerUnit":0.01,"grossQuantity":100,"grossAmount":1,"discountQuantity":0,"discountAmount":0,"netQuantity":100,"netAmount":1},
          {"product":"Copilot AI Credits","sku":"AI Credit","model":"Claude","unitType":"ai-credits","pricePerUnit":0.01,"grossQuantity":50.5,"grossAmount":0.505,"discountQuantity":50.5,"discountAmount":0.505,"netQuantity":0,"netAmount":0}]}
        """;

    [Fact]
    public async Task Copilot_sums_the_month_and_claims_no_percentage()
    {
        var http = new FakeHttp(r => FakeHttp.Json(r.RequestUri!.AbsolutePath == "/user" ? """{"login":"monalisa","id":1}""" : CopilotReport));
        var provider = new CopilotUsageProvider(new HttpClient(http), _keys, _time, NullLog.Instance);
        provider.SetKey("github_pat_secret");
        var snapshot = await provider.FetchAsync(default);
        Assert.Equal(150.5m, snapshot.Metrics.Single(m => m.Id == "credits").Value);
        Assert.Equal(1m, snapshot.Metrics.Single(m => m.Id == "billed").Value);
        Assert.All(snapshot.Metrics, m => Assert.Null(m.UsedPercent));
        Assert.Equal("https://api.github.com/users/monalisa/settings/billing/ai_credit/usage?year=2026&month=12", http.Requests[1].RequestUri!.ToString());
        await provider.FetchAsync(default);
        Assert.Equal(3, http.Requests.Count); // the login is looked up once
    }

    [Fact]
    public async Task GitHub_rate_limits_are_not_mistaken_for_a_missing_permission()
    {
        bool exhausted = true;
        var http = new FakeHttp(_ =>
        {
            var response = FakeHttp.Json("{}", HttpStatusCode.Forbidden);
            response.Headers.Add("x-ratelimit-remaining", exhausted ? "0" : "4999");
            response.Headers.Add("x-ratelimit-reset", Now.AddMinutes(30).ToUnixTimeSeconds().ToString());
            return response;
        });
        var provider = new CopilotUsageProvider(new HttpClient(http), _keys, _time, NullLog.Instance);
        provider.SetKey("github_pat_secret");
        Assert.Equal(ProviderStatus.RateLimited, (await provider.FetchAsync(default)).Status);
        _time.Now += TimeSpan.FromMinutes(31);
        exhausted = false;
        var refused = await provider.FetchAsync(default);
        Assert.Equal(ProviderStatus.AuthenticationRequired, refused.Status);
        Assert.Contains("Plan: read", refused.Message);
    }

    [Fact]
    public async Task A_rate_limit_does_not_outlast_the_clock_being_set_back()
    {
        var (provider, http) = OpenRouter(_ => FakeHttp.Json("{}", HttpStatusCode.TooManyRequests));
        provider.SetKey("sk-or-v1-secret");
        await provider.FetchAsync(default);
        _time.Now -= TimeSpan.FromDays(3);
        await provider.FetchAsync(default);
        Assert.Equal(2, http.Requests.Count);
        await provider.FetchAsync(default);
        Assert.Equal(2, http.Requests.Count);
    }

    /// <summary>Valid JSON of the wrong shape, and numbers no bill can hold.</summary>
    [Theory]
    [InlineData("[]"), InlineData("7"), InlineData("null"), InlineData("""{"usageItems":{}}""")]
    [InlineData("""{"usageItems":[{"netAmount":79228162514264337593543950335},{"netAmount":79228162514264337593543950335}]}""")]
    public async Task Copilot_answers_of_the_wrong_shape_are_an_error_not_an_exception(string body)
    {
        var http = new FakeHttp(r => FakeHttp.Json(r.RequestUri!.AbsolutePath == "/user" ? """{"login":"octocat"}""" : body));
        var provider = new CopilotUsageProvider(new HttpClient(http), _keys, _time, NullLog.Instance);
        provider.SetKey("github_pat_secret");
        Assert.Equal(ProviderStatus.Error, (await provider.FetchAsync(default)).Status);
    }

    [Theory]
    [InlineData("79228162514264337593543950335", "-79228162514264337593543950335"), InlineData("0.0000000000000000000000000001", "-79228162514264337593543950335")]
    public async Task OpenRouter_numbers_that_cannot_be_right_are_an_error_not_an_exception(string limit, string remaining)
    {
        var (provider, _) = OpenRouter(_ => FakeHttp.Json(OpenRouterKey(limit, remaining)));
        provider.SetKey("sk-or-v1-secret");
        Assert.Equal(ProviderStatus.Error, (await provider.FetchAsync(default)).Status);
    }

    private sealed class CutOff : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => throw new IOException("connection reset");
        protected override Task<Stream> CreateContentReadStreamAsync() => throw new IOException("connection reset");
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }

    [Fact]
    public async Task Losing_the_network_halfway_through_an_answer_is_offline()
    {
        var (provider, _) = OpenRouter(_ => new(HttpStatusCode.OK) { Content = new CutOff() });
        provider.SetKey("sk-or-v1-secret");
        Assert.Equal(ProviderStatus.Offline, (await provider.FetchAsync(default)).Status);
    }
}
