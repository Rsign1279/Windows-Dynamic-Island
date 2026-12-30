using Island.Core.Platform;

namespace Island.Core.Usage;

/// <summary>The providers Island ships with, in display order.</summary>
public static class UsageProviders
{
    public static IReadOnlyList<IUsageProvider> Create(ClaudeUsageProvider claude, ICredentialStore keys, HttpClient http, ILog log, TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        return
        [
            claude,
            new CodexUsageProvider(time),
            new GeminiUsageProvider(time),
            new CopilotUsageProvider(http, keys, time, log),
            new OpenRouterUsageProvider(http, keys, time, log),
            new UnsupportedUsageProvider("cursor", "Cursor",
                "Cursor documents usage data only for team administrators, not for personal plans."),
            new UnsupportedUsageProvider("anthropic-api", "Anthropic API",
                "Cost reports need an organization admin key, which Island does not ask for."),
            new UnsupportedUsageProvider("openai-api", "OpenAI API",
                "Cost reports need an organization admin key, which Island does not ask for."),
        ];
    }
}
