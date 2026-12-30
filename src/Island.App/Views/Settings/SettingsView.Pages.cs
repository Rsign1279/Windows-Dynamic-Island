using System.Globalization;
using Island.App.Controls;
using Island.Core.Launcher;
using Island.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VirtualKey = Windows.System.VirtualKey;

namespace Island.App.Views.Settings;

public sealed partial class SettingsView
{
    private static string Percent(double v) => v.ToString("P0", CultureInfo.CurrentCulture);
    private static string Plural(double n, string noun) => $"{n:0} {noun}{(n == 1 ? "" : "s")}";

    private IEnumerable<UIElement> GeneralPage()
    {
        yield return Switch("Start with Windows", "Opens Island when you sign in.", _shown.LaunchAtStartup, (s, on) => s with { LaunchAtStartup = on });
        yield return Switch("Diagnostic log", "Writes counts and error types to the logs folder on this PC. Never clipboard text, prompts, commands or keys.",
            _shown.DiagnosticLogging, (s, on) => s with { DiagnosticLogging = on });
        yield return new SettingRow("Version", _host.Version);
    }

    private IEnumerable<UIElement> DisplayPage()
    {
        var monitors = _host.Monitors();
        var ids = new List<string?> { null };
        var names = new List<string> { "Primary display" };
        foreach (var (id, name) in monitors) { ids.Add(id); names.Add(name); }
        if (_shown.MonitorId is { } saved && !ids.Contains(saved)) { ids.Add(saved); names.Add("Chosen display (not connected)"); }
        yield return Choice("Show on", null, names, ids.IndexOf(_shown.MonitorId), i => Set(s => s with { MonitorId = ids[i] }), vertical: true);

        yield return new SliderRow("Size", 0.75, 1.5, 0.05, _shown.Scale, Percent, v => Set(s => s with { Scale = Math.Round(v, 2) }));
        yield return new SliderRow("Horizontal position", -1600, 1600, 10, _shown.OffsetX,
            v => Math.Round(v) switch { 0 => "Centered", < 0 and var l => $"{-l:0} left", var r => $"{r:0} right" },
            v => Set(s => s with { OffsetX = Math.Round(v) }));
        yield return new SliderRow("Distance from the top", 0, 200, 2, _shown.OffsetY, v => $"{v:0}", v => Set(s => s with { OffsetY = Math.Round(v) }));
        var defaults = new IslandSettings();
        yield return Ui.SmallButton("Reset size and position", () =>
        {
            Set(s => s with { Scale = defaults.Scale, OffsetX = defaults.OffsetX, OffsetY = defaults.OffsetY });
            Reload();
        });

        yield return Switch("Keep above other windows", null, _shown.AlwaysOnTop, (s, on) => s with { AlwaysOnTop = on });
        yield return Switch("Hide when idle", "Leaves only a thin line at the top. Point at it to bring the island back.", _shown.AutoHide, (s, on) => s with { AutoHide = on });
        yield return Choice("While an app is full screen", null, ["Hide", "Only urgent", "Show"], _shown.Fullscreen, (s, v) => s with { Fullscreen = v });
    }

    private IEnumerable<UIElement> MotionPage()
    {
        var bounce = new SliderRow("Bounce", 0, 1, 0.1, _shown.AnimationIntensity, Percent, v => Set(s => s with { AnimationIntensity = Math.Round(v, 1) }),
            "How far shapes overshoot before they settle.") { IsEnabled = !_shown.ReducedMotion };
        yield return new SettingRow("Reduce motion", "Replaces movement with short fades. Also happens when animations are off in Windows.",
            Toggle.Create("Reduce motion", _shown.ReducedMotion, on =>
            {
                Set(s => s with { ReducedMotion = on });
                bounce.IsEnabled = !on;
            }));
        yield return bounce;
        yield return Switch("Save power with Windows energy saver", "Stops the waveform and decorative motion while energy saver is on.",
            _shown.BatterySaver, (s, on) => s with { BatterySaver = on });
    }

    private IEnumerable<UIElement> NotificationsPage()
    {
        yield return Choice("Quiet mode", "Approvals only still shows agents that cannot continue without you. Silent shows nothing until you open the island.",
            ["Off", "Approvals only", "Silent"], _shown.Quiet, (s, v) => s with { Quiet = v });
        yield return Switch("Finished tasks", null, _shown.NotifyCompletion, (s, on) => s with { NotifyCompletion = on });
        yield return Switch("Failed or blocked tasks", null, _shown.NotifyFailure, (s, on) => s with { NotifyFailure = on });
        yield return Switch("Usage limits", "When a limit chosen under AI usage is reached.", _shown.NotifyUsage, (s, on) => s with { NotifyUsage = on });
    }

    private IEnumerable<UIElement> ShortcutsPage()
    {
        yield return Ui.Paragraph("These work in every app. Select one, then press the new keys. Backspace removes it.");
        yield return Hotkey("Open or close Island", s => s.HotkeyToggle, (s, v) => s with { HotkeyToggle = v });
        yield return Hotkey("Open apps", s => s.HotkeyLauncher, (s, v) => s with { HotkeyLauncher = v });
        yield return Hotkey("Open clipboard", s => s.HotkeyClipboard, (s, v) => s with { HotkeyClipboard = v });
    }

    private StackPanel Hotkey(string title, Func<IslandSettings, string> get, Func<IslandSettings, string, IslandSettings> set)
    {
        var outcome = Outcome();
        HotkeyBox? box = null;
        box = new HotkeyBox(title, get(_shown), keys =>
        {
            if (keys == get(_shown)) { Report(outcome, null, false); return; }
            string[] others = [_shown.HotkeyToggle, _shown.HotkeyLauncher, _shown.HotkeyClipboard];
            var problem = keys.Length == 0 ? null
                : others.Contains(keys, StringComparer.OrdinalIgnoreCase) ? $"{keys} is already used by another Island shortcut."
                : _host.ValidateHotkey(keys);
            Report(outcome, problem, true);
            if (problem is not null) return;
            Set(s => set(s, keys));
            box!.Show(keys);
        }, reason => Report(outcome, reason, true), _host.PauseHotkeys);
        var panel = new StackPanel();
        panel.Children.Add(new SettingRow(title, null, box));
        panel.Children.Add(outcome);
        return panel;
    }

    private IEnumerable<UIElement> MusicPage()
    {
        yield return Choice("Waveform", "Automatic follows the sound that is playing. The sound is measured in memory and never recorded. Decorative does not listen at all.",
            ["Automatic", "Decorative", "Off"], _shown.Visualizer, (s, v) => s with { Visualizer = v });
        yield return Switch("Color from artwork", "Tints the waveform and progress line to match the album.", _shown.AdaptiveColor, (s, on) => s with { AdaptiveColor = on });
    }

    private IEnumerable<UIElement> FilesPage()
    {
        yield return Switch("Keep files after a restart", "Remembers which files are on the shelf. The shelf only points to files; it never copies, moves or deletes them.",
            _shown.ShelfPersistent, (s, on) => s with { ShelfPersistent = on });
    }

    private IEnumerable<UIElement> ClipboardPage()
    {
        var clipboard = _services.Clipboard;
        yield return Switch("Clipboard history", "Keeps what you copy, encrypted for your Windows account on this PC.", _shown.ClipboardEnabled, (s, on) => s with { ClipboardEnabled = on });
        yield return new SettingRow("Pause", "Records nothing until you turn this off or Island restarts.",
            Toggle.Create("Pause", clipboard.IsPaused, on => clipboard.IsPaused = on));
        yield return Switch("Skip sensitive text", "Leaves out text that looks like a password, key or card number. It cannot catch everything.",
            _shown.ClipboardSkipSensitive, (s, on) => s with { ClipboardSkipSensitive = on });
        yield return new SliderRow("Keep for", 1, 90, 1, _shown.ClipboardRetentionDays, v => Plural(v, "day"),
            v => Set(s => s with { ClipboardRetentionDays = (int)v }), "Pinned items stay until you delete them.");
        yield return new SliderRow("Keep at most", 50, 1000, 50, _shown.ClipboardMaxItems, v => Plural(v, "item"), v => Set(s => s with { ClipboardMaxItems = (int)v }));

        yield return Ui.SectionHeader("Never record from");
        foreach (var app in _shown.ClipboardExcludedApps)
            yield return Entry(app, null, $"Remove {app}", () =>
            {
                Set(s => s with { ClipboardExcludedApps = [.. s.ClipboardExcludedApps.Where(a => a != app)] });
                Reload();
            });
        var field = Ui.TextField("Program to exclude", "Program name, e.g. Notes.exe", 100);
        yield return AddForm([field], "Add program", () =>
        {
            var name = field.Text.Trim();
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "Enter the program's file name without a folder, for example Notes.exe.";
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name += ".exe";
            if (_shown.ClipboardExcludedApps.Contains(name, StringComparer.OrdinalIgnoreCase)) return $"{name} is already on the list.";
            Set(s => s with { ClipboardExcludedApps = [.. s.ClipboardExcludedApps, name] });
            return null;
        });

        yield return Ui.SectionHeader("History");
        var outcome = Outcome();
        void Clear(bool includePinned) => Run(null, outcome, "The history could not be cleared.", async ct =>
        {
            var left = await Task.Run(() =>
            {
                clipboard.Clear(includePinned);
                return clipboard.Search(null, int.MaxValue).Any(i => includePinned || !i.Pinned); // failures are only logged
            }, ct);
            ct.ThrowIfCancellationRequested();
            Report(outcome, left ? "Some items could not be deleted." : "Cleared.", left);
        });
        yield return new ConfirmRow("Clear history", "Pinned items stay.", "Clear", "Clear history", () => Clear(false));
        yield return new ConfirmRow("Clear everything", "Deletes pinned items too.", "Clear", "Clear everything", () => Clear(true));
        yield return outcome;
    }

    private IEnumerable<UIElement> AppsPage()
    {
        yield return Ui.SectionHeader("Pinned");
        if (_shown.PinnedApps.Count == 0) yield return Ui.Paragraph("Nothing is pinned. Pin an app from the apps panel.");
        foreach (var item in _shown.PinnedApps)
            yield return Entry(item.Name, null, $"Unpin {item.Name}", () => { _services.Launcher.SetPinned(item, false); Reload(); });

        yield return Ui.SectionHeader("Your shortcuts");
        if (_shown.CustomShortcuts.Count == 0) yield return Ui.Paragraph("Add a program, folder or website that is not in the Start menu.");
        foreach (var item in _shown.CustomShortcuts)
            yield return Entry(item.Name, item.Target, $"Remove {item.Name}", () => { _services.Launcher.RemoveCustom(item.Id); Reload(); });

        LaunchKind[] kinds = [LaunchKind.Executable, LaunchKind.Folder, LaunchKind.Website];
        string[] hints = [@"C:\Tools\tool.exe", @"D:\Projects", "https://example.com"];
        var kind = 0;
        var target = Ui.TextField("Path or address", hints[kind], 2048);
        var name = Ui.TextField("Name", "Name (optional)", 80);
        yield return new SegmentedPicker("Kind of shortcut", ["Program", "Folder", "Website"], kind, i => { kind = i; target.PlaceholderText = hints[i]; });
        yield return AddForm([target, name], "Add shortcut", () => _services.Launcher.AddCustom(name.Text, kinds[kind], target.Text));
    }

    /// <summary>Fields with one button. <paramref name="add"/> returns why the input was refused, or null when it was added.</summary>
    private StackPanel AddForm(TextBox[] fields, string label, Func<string?> add)
    {
        var outcome = Outcome();
        var panel = new StackPanel { Spacing = Tokens.S2 };
        void Submit()
        {
            var problem = add();
            Report(outcome, problem, true);
            if (problem is null) Reload();
        }
        foreach (var field in fields)
        {
            field.KeyDown += (_, e) =>
            {
                if (e.Key != VirtualKey.Enter) return;
                e.Handled = true;
                Submit();
            };
            panel.Children.Add(field);
        }
        panel.Children.Add(outcome);
        panel.Children.Add(Ui.SmallButton(label, Submit));
        return panel;
    }
}
