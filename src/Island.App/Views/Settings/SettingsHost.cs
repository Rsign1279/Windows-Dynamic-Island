using Island.Core.Agents;
using Island.Core.Usage;

namespace Island.App.Views.Settings;

/// <summary>What the settings panel needs beyond the services every view gets. All members are called on the UI thread.</summary>
/// <param name="UsageProviders">Every provider Island ships with, enabled or not, in display order.</param>
/// <param name="Monitors">Connected monitors; the id is what <c>IslandSettings.MonitorId</c> stores.</param>
/// <param name="ValidateHotkey">
/// Null when Windows would accept this shortcut now, otherwise the reason to show. Must test it against Windows, because
/// another app may own it. The text is always a valid <see cref="Core.Platform.HotkeyGesture"/>.
/// </param>
/// <param name="PauseHotkeys">Unregisters Island's hotkeys until disposed, so that a current shortcut can be typed.</param>
/// <param name="OpenDataFolder">Opens the data folder in File Explorer.</param>
/// <param name="DeleteAllData">
/// Deletes settings, databases, logs and stored API keys, and restarts Island clean. Agent hooks are left alone, because
/// they live in other tools' files. Returns only on failure, with the reason to show.
/// </param>
/// <param name="Version">Shown in the general section.</param>
public sealed record SettingsHost(
    IAgentIntegrationManager Integrations,
    IUsageControl Usage,
    IReadOnlyList<IUsageProvider> UsageProviders,
    Func<IReadOnlyList<(string Id, string Name)>> Monitors,
    Func<string, string?> ValidateHotkey,
    Func<IDisposable> PauseHotkeys,
    Action OpenDataFolder,
    Func<Task<string>> DeleteAllData,
    string Version);
