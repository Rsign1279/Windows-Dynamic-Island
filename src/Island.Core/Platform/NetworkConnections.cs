namespace Island.Core.Platform;

/// <summary>
/// Every address Island itself connects to, as shown in the privacy settings. A test compares this with the
/// addresses in the source, so a new connection cannot be added without telling the user.
/// </summary>
public static class NetworkConnections
{
    public static IReadOnlyList<(string Host, string Purpose)> All { get; } =
    [
        ("api.github.com", "Reads your GitHub Copilot usage with the token you added."),
        ("openrouter.ai", "Reads the usage of the OpenRouter key you added."),
    ];
}
