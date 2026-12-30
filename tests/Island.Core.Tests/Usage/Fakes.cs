using System.Net;
using Island.Core.Settings;
using Island.Core.Usage;

namespace Island.Core.Tests.Usage;

internal sealed class FakeTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now = now;
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

internal sealed class FakeSettings : ISettingsService
{
    public IslandSettings Current { get; private set; } = new();
    public event Action<IslandSettings, IslandSettings>? Changed;
    public void Update(Func<IslandSettings, IslandSettings> change)
    {
        var old = Current;
        Current = change(old);
        Changed?.Invoke(old, Current);
    }
}

internal sealed class FakeProvider(string id, Func<int, Task<UsageSnapshot>> fetch) : IUsageProvider
{
    public int Calls;
    public string Id => id;
    public string DisplayName => id;
    public Task<UsageSnapshot> FetchAsync(CancellationToken ct) => fetch(Interlocked.Increment(ref Calls));

    public static UsageSnapshot Snapshot(string id, DateTimeOffset asOf, double percent, DateTimeOffset? resets, ProviderStatus status = ProviderStatus.Ok) =>
        new(id, id, status, status == ProviderStatus.Ok
            ? [new("w", "5-hour limit", MetricKind.SubscriptionWindow, MetricConfidence.Verified, percent, ResetsAt: resets)] : [], asOf, "test",
            status == ProviderStatus.Ok ? null : "down");
}

internal sealed class FakeCredentials : ICredentialStore
{
    public readonly Dictionary<string, string> Items = [];
    public string? Read(string name) => Items.GetValueOrDefault(name);
    public void Write(string name, string secret) => Items[name] = secret;
    public void Delete(string name) => Items.Remove(name);
}

internal sealed class FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public readonly List<HttpRequestMessage> Requests = [];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request);
        return Task.FromResult(respond(request));
    }

    public static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(body) };
}

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("island-usage-").FullName;
    public string File(string relative, string text)
    {
        var path = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text);
        return path;
    }
    public void Dispose() => Directory.Delete(Path, recursive: true);
}
