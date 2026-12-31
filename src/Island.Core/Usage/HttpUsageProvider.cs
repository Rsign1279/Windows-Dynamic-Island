using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Island.Core.Platform;

namespace Island.Core.Usage;

/// <summary>
/// Base for providers that call a documented API with a key the user entered in Island. The key is read for each
/// request, sent only to the provider's fixed address, and never logged; neither are response bodies.
/// </summary>
public abstract class HttpUsageProvider(HttpClient http, ICredentialStore keys, TimeProvider time, ILog log) : IKeyedUsageProvider
{
    private const int MaxResponse = 2 * 1024 * 1024;
    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(24), RequestTimeout = TimeSpan.FromSeconds(20);
    private DateTimeOffset _limitedAt, _notBefore;
    private string? _limitedKey;

    public abstract string Id { get; }
    public abstract string DisplayName { get; }
    public abstract string KeyHelp { get; }
    protected abstract string Source { get; }
    protected DateTimeOffset Now => time.GetUtcNow();
    private string CredentialName => $"usage/{Id}";

    public bool HasKey => keys.Read(CredentialName) is { Length: > 0 };

    public virtual void SetKey(string? key)
    {
        key = key?.Trim();
        if (string.IsNullOrEmpty(key)) { keys.Delete(CredentialName); return; }
        // Anything else could not be sent in a header anyway. The text is not repeated in the message.
        if (key.Length is < 8 or > 512 || key.Any(c => c is <= ' ' or > '~'))
            throw new ArgumentException("That does not look like a key. Copy it again without spaces.");
        keys.Write(CredentialName, key);
    }

    /// <summary>A client with the limits these providers rely on. Redirects are refused, so a key cannot follow one.</summary>
    public static HttpClient CreateClient() => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    { Timeout = RequestTimeout, MaxResponseContentBufferSize = MaxResponse };

    protected abstract Task<IReadOnlyList<UsageMetric>> ReadAsync(string key, CancellationToken ct);

    /// <summary>What a refusal means for this provider, or null for a plain error.</summary>
    protected virtual string? Refusal(HttpStatusCode code) =>
        code is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? $"{DisplayName} did not accept the key." : null;

    public async Task<UsageSnapshot> FetchAsync(CancellationToken ct)
    {
        if (keys.Read(CredentialName) is not { Length: > 0 } key) return Result(ProviderStatus.AuthenticationRequired, KeyHelp);
        // A limit from the future was noted before the clock was set back.
        if (Now < _notBefore && Now >= _limitedAt && key == _limitedKey) return Limited();
        try
        {
            return new(Id, DisplayName, ProviderStatus.Ok, await ReadAsync(key, ct), Now, Source);
        }
        catch (UsageHttpException ex) when (ex.RetryAfter is { } wait)
        {
            _limitedAt = Now;
            _notBefore = _limitedAt + (wait < MaxWait ? wait : MaxWait);
            _limitedKey = key;
            return Limited();
        }
        catch (UsageHttpException ex)
        {
            log.Info("usage", $"{Id}: HTTP {(int)ex.Code}");
            return Refusal(ex.Code) is { } reason
                ? Result(ProviderStatus.AuthenticationRequired, reason)
                : Result(ProviderStatus.Error, $"{DisplayName} answered with an error ({(int)ex.Code}).");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            log.Info("usage", $"{Id}: {(ex as HttpRequestException)?.HttpRequestError.ToString() ?? "connection lost"}");
            return Result(ProviderStatus.Offline, $"{DisplayName} could not be reached.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Result(ProviderStatus.Offline, $"{DisplayName} took too long to answer.");
        }
        catch (Exception ex) when (ex is JsonException or OverflowException)
        {
            return Result(ProviderStatus.Error, $"{DisplayName} sent an answer Island does not understand.");
        }
    }

    protected async Task<JsonDocument> GetAsync(string url, string key, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Island", "1.0"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        // Limits of our own, whatever client was passed in. Its timeout would not cover reading the body.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode != HttpStatusCode.OK) throw new UsageHttpException(response.StatusCode, RetryAfter(response));
        await using var body = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var content = new MemoryStream();
        var chunk = new byte[16 * 1024];
        for (int read; (read = await body.ReadAsync(chunk, timeout.Token)) > 0;)
        {
            if (content.Length + read > MaxResponse) throw new JsonException("The answer is too large.");
            content.Write(chunk, 0, read);
        }
        return JsonDocument.Parse(content.ToArray());
    }

    /// <summary>How long the provider asked us to wait, or null when this is not a rate limit.</summary>
    private TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        TimeSpan? asked = response.Headers.RetryAfter is { } header ? header.Delta ?? header.Date - Now : null;
        // GitHub reports an exhausted limit as 403 or 429 with these headers
        // (https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api).
        if (asked is null && Header("x-ratelimit-remaining") == 0 && Header("x-ratelimit-reset") is > 0 and < 32_503_680_000 and var reset)
            asked = DateTimeOffset.FromUnixTimeSeconds(reset) - Now;
        bool limited = response.StatusCode == HttpStatusCode.TooManyRequests
            || (asked is not null && response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.ServiceUnavailable);
        if (!limited) return null;
        return asked is { } wait && wait > TimeSpan.FromSeconds(1) ? wait : TimeSpan.FromMinutes(1);

        long? Header(string name) => response.Headers.TryGetValues(name, out var v) && long.TryParse(v.First(), out var n) ? n : null;
    }

    private UsageSnapshot Limited() => Result(ProviderStatus.RateLimited, $"{DisplayName} asked Island to wait before trying again.");
    private UsageSnapshot Result(ProviderStatus status, string message) => new(Id, DisplayName, status, [], null, Source, message);
}

public sealed class UsageHttpException(HttpStatusCode code, TimeSpan? retryAfter) : Exception($"HTTP {(int)code}")
{
    public HttpStatusCode Code => code;
    public TimeSpan? RetryAfter => retryAfter;
}
