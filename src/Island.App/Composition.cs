using System.Diagnostics;
using System.Reflection;
using Island.App.Controls;
using Island.App.Motion;
using Island.App.Shell;
using Island.App.Views;
using Island.App.Views.Agents;
using Island.App.Views.Clipboard;
using Island.App.Views.Home;
using Island.App.Views.Launcher;
using Island.App.Views.Media;
using Island.App.Views.Notification;
using Island.App.Views.Settings;
using Island.App.Views.Shelf;
using Island.App.Views.Usage;
using Island.Core.Activities;
using Island.Core.Agents;
using Island.Core.Clipboard;
using Island.Core.Launcher;
using Island.Core.Platform;
using Island.Core.Settings;
using Island.Core.Shelf;
using Island.Core.Storage;
using Island.Core.Usage;
using Island.Windows.Agents;
using Island.Windows.Clipboard;
using Island.Windows.Credentials;
using Island.Windows.Launcher;
using Island.Windows.Media;
using Island.Windows.Shelf;
using Island.Windows.Shell;
using ActivityKind = Island.Core.Activities.ActivityKind;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;

namespace Island.App;

/// <summary>Builds the object graph, connects Windows messages to it and tears it down. The only class that knows every part.</summary>
internal sealed class Composition(SingleInstance instance)
{
    private readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();
    private readonly AppPaths _paths = AppPaths.Default;
    private readonly Stack<IDisposable> _owned = new();
    private readonly uint _taskbarCreated = Win32.RegisterWindowMessage("TaskbarCreated");
    private FileLog _log = null!;
    private SettingsStore _settings = null!;
    private IslandShell _shell = null!;
    private Hotkeys _hotkeys = null!;
    private TrayIcon _tray = null!;
    private FullscreenWatcher _fullscreen = null!;
    private ClipboardService _clipboard = null!;
    private bool _quitting, _saveFailed;

    private T Own<T>(T item) where T : IDisposable { _owned.Push(item); return item; }

    public void Start()
    {
        _log = Own(new FileLog(_paths));
        _settings = new SettingsStore(_paths, _log);
        _log.Enabled = _settings.Current.DiagnosticLogging;
        var probe = new global::Windows.UI.ViewManagement.UISettings();
        probe.AnimationsEnabledChanged += (_, _) => _log.Info("probe", $"AnimationsEnabledChanged {probe.AnimationsEnabled}");
        (bool, bool) before = default;
        var poll = new System.Threading.Timer(_ =>
        {
            var now = (SystemState.AnimationsEnabled, probe.AnimationsEnabled);
            if (now != before) _log.Info("probe", $"poll: SystemParametersInfo {now.Item1}, UISettings {now.Item2}");
            before = now;
        }, null, 0, 20);
        GC.KeepAlive(poll); s_probe = (poll, probe);
        var system = Own(new SystemState());

        var scheduler = Own(new ActivityScheduler());
        scheduler.Configure(_settings.Current.Quiet, _settings.Current.Fullscreen);
        _shell = Own(new IslandShell(scheduler, _settings, system, s => HostWindowFinder.Focus(s.HostProcessId, s.ProjectName), _log));
        _hotkeys = Own(new Hotkeys(_shell.Window.Hwnd, _log));
        _shell.Window.MessageHook = OnMessage;
        Win32.WTSRegisterSessionNotification(_shell.Window.Hwnd, 0);
        // Before anything that can fail or take time: a running instance can always be found and asked to quit.
        instance.Listen(() => _ui.TryEnqueue(() => { if (!_quitting) _shell.OpenCurrent(); }), () => _ui.TryEnqueue(Quit));

        // The island appears before any service starts; none of them may delay it.
        _shell.Start();
        _log.Info("app", $"visible after {(DateTime.Now - Program.StartedAt).TotalMilliseconds:0} ms");

        var database = Own(new IslandDatabase(_paths, _log));
        var media = Own(new MediaService(_log));
        var spectrum = Own(new SpectrumService(media, _log));
        var agents = Own(new AgentService(_settings, _log));
        var http = Own(HttpUsageProvider.CreateClient());
        var credentials = new CredentialStore(_log);
        var claude = new ClaudeUsageProvider(_paths.Root, _log);
        var providers = UsageProviders.Create(claude, credentials, http, _log);
        var usage = Own(new UsageService(providers, _settings, _paths.Root, _log));
        var shelf = Own(new ShelfService(new FileShell(_log), _settings, database, _log));
        _clipboard = Own(new ClipboardService(new ClipboardStore(database, new DpapiProtector(), _log), Own(new ClipboardMonitor(_log)), _settings, _log));
        var launcher = Own(new LauncherService(new AppShell(_log), _settings, new LaunchHistory(database, _log), _log));
        agents.StatusLineReceived += json => claude.IngestStatusLine(json);

        var services = new AppServices(media, spectrum, agents, usage, shelf, _clipboard, launcher, _settings, _shell, _log);
        var host = new SettingsHost(new IntegrationInstaller(_log), usage, providers,
            () => [.. Monitors.All().Select(m => (m.Id, m.Name))], ValidateHotkey, PauseHotkeys, OpenDataFolder, DeleteAllData, Version);
        _shell.Register(ActivityKind.Media, () => new MediaView(services));
        _shell.Register(ActivityKind.Agents, () => new AgentsView(services));
        _shell.Register(ActivityKind.Approval, () => new ApprovalView(services));
        _shell.Register(ActivityKind.Usage, () => new UsageView(services));
        _shell.Register(ActivityKind.FileShelf, () => new ShelfView(services));
        _shell.Register(ActivityKind.Clipboard, () => new ClipboardView(services));
        _shell.Register(ActivityKind.Launcher, () => new LauncherView(services));
        _shell.Register(ActivityKind.Settings, () => new SettingsView(services, host));
        _shell.Register(ActivityKind.Home, () => new HomeView(services));
        _shell.Register(ActivityKind.Notification, () => new NotificationView(services));
        _shell.FilesDropped = async paths =>
        {
            var added = await shelf.AddAsync(paths);
            if (added == paths.Count) return;
            var left = paths.Count - added;
            _shell.Notify(left == 1 ? "1 item was not added" : $"{left} items were not added",
                shelf.Items.Count >= ShelfService.MaxItems ? "The shelf is full." : "They are on the shelf already, or no longer exist.");
        };
        _shell.Presented += MeasureFrames;

        Own(new ActivityBridge(scheduler, media, agents, usage, _settings));
        if (!Own(new HookPipe(agents, _log)).Start())
            _shell.Notify("Coding agents cannot connect", "Another program uses ISLAND's connection. Agents ask in their own window.");
        usage.Start();

        _tray = Own(new TrayIcon(_shell.Window.Hwnd, () => _shell.ToggleCurrent(), TrayMenu));
        _fullscreen = Own(new FullscreenWatcher(() => _shell.Monitor?.Handle ?? 0));
        _fullscreen.Changed += _shell.SetFullscreen;
        _fullscreen.Failed += e => _log.Error("shell", "checking for a fullscreen window failed", e);
        _fullscreen.ForegroundChanged += window =>
        {
            if (_settings.Current.AlwaysOnTop) _shell.Window.SetTopmost(true);
            _shell.OnForegroundChanged(window);
        };
        _shell.Placed += _fullscreen.Evaluate;
        _fullscreen.Evaluate();
        ApplyHotkeys();
        _settings.Changed += OnSettings;
        _log.Info("app", $"ready after {(DateTime.Now - Program.StartedAt).TotalMilliseconds:0} ms");
    }

    private static string Version => Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    private static object? s_probe;
    private nint? OnMessage(uint msg, nint w, nint l)
    {
        if (msg == _taskbarCreated && _taskbarCreated != 0)
        {
            // Explorer restarted: it has lost our icon, and its new taskbar may cover the island.
            _tray?.Show();
            _shell.Place();
            if (_settings.Current.AlwaysOnTop) _shell.Window.SetTopmost(true);
            return null;
        }
        if (msg == Win32.WM_SETTINGCHANGE) _log.Info("probe", $"WM_SETTINGCHANGE w={w:x} l={(l == 0 ? "-" : System.Runtime.InteropServices.Marshal.PtrToStringUni(l))} animations={SystemState.AnimationsEnabled} uisettings={(new global::Windows.UI.ViewManagement.UISettings().AnimationsEnabled)}");
        switch ((int)msg)
        {
            case Win32.WM_HOTKEY: _hotkeys.OnHotkey((int)w); return 0;
            case (int)TrayIcon.Message: _tray?.OnMessage(w, l); return 0;
            case Win32.WM_DISPLAYCHANGE or Win32.WM_DPICHANGED or Win32.WM_SETTINGCHANGE:
                _ui.TryEnqueue(() => // after WinUI has processed it as well
                {
                    if (_quitting) return;
                    _shell.Place();
                    _shell.OnSystem();
                });
                return null;
            case Win32.WM_POWERBROADCAST when w == 0x12: // PBT_APMRESUMEAUTOMATIC
                _ui.TryEnqueue(() =>
                {
                    if (_quitting) return;
                    _shell.Place();
                    if (_settings.Current.AlwaysOnTop) _shell.Window.SetTopmost(true);
                });
                return null;
            case Win32.WM_WTSSESSION_CHANGE when w is 7 or 8: // locked, unlocked
                _ui.TryEnqueue(() => { if (!_quitting) _shell.SetAway(w == 7); });
                return 0;
            case Win32.WM_ENDSESSION when w != 0: Teardown(); return 0;
        }
        return null;
    }

    private void OnSettings(IslandSettings old, IslandSettings now) => _ui.TryEnqueue(() =>
    {
        if (_quitting) return;
        _log.Enabled = now.DiagnosticLogging;
        if (_settings.LastSaveFailed && !_saveFailed) _shell.Notify("Settings could not be saved", "They apply until ISLAND closes.");
        _saveFailed = _settings.LastSaveFailed;
        if ((old.HotkeyToggle, old.HotkeyLauncher, old.HotkeyClipboard) != (now.HotkeyToggle, now.HotkeyLauncher, now.HotkeyClipboard)) ApplyHotkeys();
        if (old.LaunchAtStartup != now.LaunchAtStartup) SetStartup(now.LaunchAtStartup);
    });

    private void SetStartup(bool enabled)
    {
        try { Startup.Set(enabled, Environment.ProcessPath!); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _log.Error("app", "startup registration failed", e);
            _shell.Notify("Could not change startup", "Windows or your organization blocked it.");
        }
    }

    // ---- hotkeys ------------------------------------------------------------------------------------------------

    private int _hotkeyPauses;

    private void ApplyHotkeys()
    {
        if (_hotkeyPauses > 0) return;
        var s = _settings.Current;
        var taken = _hotkeys.Apply(
        [
            (s.HotkeyToggle, () => _shell.ToggleCurrent()),
            (s.HotkeyLauncher, () => _shell.Toggle(ActivityKind.Launcher)),
            (s.HotkeyClipboard, () => _shell.Toggle(ActivityKind.Clipboard)),
        ]);
        if (taken.Count > 0) _shell.Notify($"{string.Join(" and ", taken)} {(taken.Count == 1 ? "does" : "do")} not work", "Another app uses it. Choose a different shortcut in Settings.");
    }

    private string? ValidateHotkey(string text) => HotkeyGesture.Parse(text) is { } g && _hotkeys.IsAvailable(g) ? null : "Another app already uses this shortcut.";

    private IDisposable PauseHotkeys()
    {
        if (_hotkeyPauses++ == 0) _hotkeys.Apply([]);
        return new Undo(() => { if (--_hotkeyPauses == 0) ApplyHotkeys(); });
    }

    private sealed class Undo(Action action) : IDisposable
    {
        private Action? _action = action;
        public void Dispose() { _action?.Invoke(); _action = null; }
    }

    // ---- tray and lifetime --------------------------------------------------------------------------------------

    private IReadOnlyList<(string, bool, Action)> TrayMenu() =>
    [
        ("Open", false, () => _shell.Open(ActivityKind.Home)),
        ("Settings", false, () => _shell.Open(ActivityKind.Settings)),
        ("-", false, () => { }),
        ("Pause clipboard history", _clipboard.IsPaused, () => _clipboard.IsPaused = !_clipboard.IsPaused),
        ("Quiet mode", _settings.Current.Quiet != QuietMode.Off,
            () => _settings.Update(s => s with { Quiet = s.Quiet == QuietMode.Off ? QuietMode.ApprovalsOnly : QuietMode.Off })),
        ("-", false, () => { }),
        ("Quit ISLAND", false, Quit),
    ];

    private void OpenDataFolder()
    {
        Directory.CreateDirectory(_paths.Root);
        using var _ = Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { ArgumentList = { _paths.Root } });
    }

    /// <summary>A second process does the deleting, because this one holds the files open.</summary>
    private Task<string> DeleteAllData()
    {
        try
        {
            Program.StartAgain("--reset");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            _log.Error("app", "reset failed to start", e);
            return Task.FromResult("Could not restart ISLAND. Nothing was deleted.");
        }
        return new TaskCompletionSource<string>().Task; // --reset asks this process to quit
    }

    /// <summary>Runs in a separate process while no other instance is running.</summary>
    public static bool Reset()
    {
        var paths = AppPaths.Default;
        try
        {
            var credentials = new CredentialStore(NullLog.Instance);
            foreach (var p in UsageProviders.Create(new ClaudeUsageProvider(paths.Root, NullLog.Instance), credentials, new HttpClient(), NullLog.Instance).OfType<IKeyedUsageProvider>())
                if (p.HasKey) p.SetKey(null);
            paths.DeleteData();
            Startup.Set(false, Environment.ProcessPath!);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool UninstallIntegrations()
    {
        var manager = new IntegrationInstaller(NullLog.Instance);
        return Task.Run(async () =>
        {
            var ok = true;
            foreach (var i in await manager.ListAsync())
                if (i.Status is IntegrationStatus.Installed or IntegrationStatus.Outdated) ok &= (await manager.UninstallAsync(i.Id)).Success;
                else if (i.Status == IntegrationStatus.Error) ok = false; // our hooks may still be in a file that cannot be read
            return ok;
        }).GetAwaiter().GetResult();
    }

    internal void Quit()
    {
        Teardown();
        App.Current.Exit();
    }

    private void Teardown()
    {
        if (_quitting) return;
        _quitting = true;
        if (_settings is not null) _settings.Changed -= OnSettings; // null when not even the settings could be read
        while (_owned.TryPop(out var item))
        {
            // Every part gets its chance to close: pending approvals are released and the database is flushed.
            try { item.Dispose(); }
            catch (Exception e) { App.Fatal("shutdown", e); }
        }
    }

    // ---- diagnostics --------------------------------------------------------------------------------------------

    private bool _measuring;

    /// <summary>With diagnostic logging on, records frame intervals during each transition.</summary>
    private async void MeasureFrames(IslandPresentation p)
    {
        if (!_settings.Current.DiagnosticLogging || _measuring) return;
        _measuring = true;
        try { _log.Info("frames", $"{p.Primary?.Kind.ToString() ?? "Dormant"}/{p.Size}: {await FrameProbe.MeasureAsync(TimeSpan.FromMilliseconds(700))}"); }
        catch (Exception e) { _log.Error("frames", "measurement failed", e); }
        finally { _measuring = false; }
    }
}
