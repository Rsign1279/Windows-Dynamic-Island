using Island.Core.Launcher;

namespace Island.Core.Settings;

public enum FullscreenBehavior { Hide, ShowUrgentOnly, AlwaysShow }
public enum QuietMode { Off, ApprovalsOnly, Silent }
public enum VisualizerMode { Automatic, Decorative, Off }

/// <summary>All user preferences. Every property has a safe default, so a partial or older file still loads.</summary>
public sealed record IslandSettings
{
    public const int CurrentVersion = 1;
    public int Version { get; init; } = CurrentVersion;

    // Placement
    public string? MonitorId { get; init; }              // null = primary
    public double OffsetX { get; init; }                 // DIPs from the center of the monitor
    public double OffsetY { get; init; } = 8;            // DIPs from the top edge
    public double Scale { get; init; } = 1.0;            // 0.75 to 1.5
    public bool AlwaysOnTop { get; init; } = true;
    public bool AutoHide { get; init; }
    public FullscreenBehavior Fullscreen { get; init; } = FullscreenBehavior.ShowUrgentOnly;
    public bool LaunchAtStartup { get; init; }

    // Motion
    public double AnimationIntensity { get; init; } = 1.0; // 0 to 1; scales overshoot
    public bool ReducedMotion { get; init; }               // the Windows setting is honored as well
    public bool BatterySaver { get; init; } = true;        // cut visuals while Windows energy saver is on

    // Music
    public VisualizerMode Visualizer { get; init; } = VisualizerMode.Automatic;
    public bool AdaptiveColor { get; init; } = true;

    // Clipboard
    public bool ClipboardEnabled { get; init; } = true;
    public int ClipboardRetentionDays { get; init; } = 7;
    public int ClipboardMaxItems { get; init; } = 200;
    public bool ClipboardSkipSensitive { get; init; } = true;
    public IReadOnlyList<string> ClipboardExcludedApps { get; init; } = ["1Password.exe", "Bitwarden.exe", "KeePass.exe", "KeePassXC.exe"];

    // Shelf
    public bool ShelfPersistent { get; init; }

    // Launcher
    public IReadOnlyList<LaunchItem> PinnedApps { get; init; } = [];
    public IReadOnlyList<LaunchItem> CustomShortcuts { get; init; } = [];

    // AI
    public IReadOnlyList<string> DisabledUsageProviders { get; init; } = [];
    public int UsageRefreshMinutes { get; init; } = 5;
    public IReadOnlyList<int> UsageThresholds { get; init; } = [75, 90];
    public bool AgentApprovalsEnabled { get; init; } = true;

    // Notifications
    public QuietMode Quiet { get; init; } = QuietMode.Off;
    public bool NotifyCompletion { get; init; } = true;
    public bool NotifyFailure { get; init; } = true;
    public bool NotifyUsage { get; init; } = true;

    // Hotkeys, e.g. "Ctrl+Alt+Space"; empty = unassigned
    public string HotkeyToggle { get; init; } = "Ctrl+Alt+I";
    public string HotkeyLauncher { get; init; } = "Ctrl+Alt+Space";
    public string HotkeyClipboard { get; init; } = "Ctrl+Alt+V";

    public bool DiagnosticLogging { get; init; }
}

public interface ISettingsService
{
    IslandSettings Current { get; }
    /// <summary>Raised after a change is applied, with (old, new).</summary>
    event Action<IslandSettings, IslandSettings>? Changed;
    /// <summary>Applies, normalizes and persists a change.</summary>
    void Update(Func<IslandSettings, IslandSettings> change);
}
