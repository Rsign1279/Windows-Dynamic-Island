using Island.Core.Activities;
using Island.Core.Agents;
using Island.Core.Clipboard;
using Island.Core.Launcher;
using Island.Core.Media;
using Island.Core.Platform;
using Island.Core.Settings;
using Island.Core.Shelf;
using Island.Core.Usage;

namespace Island.App.Views;

/// <summary>What a view may ask the shell to do.</summary>
public interface IShellNavigator
{
    /// <summary>Opens a panel as a user interaction.</summary>
    void Open(ActivityKind kind);
    /// <summary>Ends the user interaction and returns to whatever is ongoing.</summary>
    void Close();
    /// <summary>Shows a short message, e.g. an error from a user action.</summary>
    void Notify(string title, string? detail = null);
    /// <summary>Focuses the terminal or IDE that hosts an agent session. False when it cannot be found.</summary>
    bool FocusAgentHost(AgentSession session);
    /// <summary>Keeps the panel open while a drag out, menu or dialog is in progress.</summary>
    IDisposable HoldOpen();
}

/// <summary>Services passed to views. Interfaces only, so a view never depends on a platform class.</summary>
public sealed record AppServices(
    IMediaService Media,
    ISpectrumService Spectrum,
    IAgentService Agents,
    IUsageService Usage,
    IShelfService Shelf,
    IClipboardService Clipboard,
    ILauncherService Launcher,
    ISettingsService Settings,
    IShellNavigator Shell,
    ILog Log);
