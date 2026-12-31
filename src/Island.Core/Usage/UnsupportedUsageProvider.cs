namespace Island.Core.Usage;

/// <summary>Says why a product people will look for shows no numbers.</summary>
public sealed class UnsupportedUsageProvider(string id, string displayName, string reason) : IUsageProvider
{
    public string Id => id;
    public string DisplayName => displayName;
    public Task<UsageSnapshot> FetchAsync(CancellationToken ct) =>
        Task.FromResult(new UsageSnapshot(id, displayName, ProviderStatus.Unsupported, [], null, "None", reason));
}
