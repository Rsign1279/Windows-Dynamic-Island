using System.Runtime.InteropServices;

namespace Island.Windows.Shell;

/// <summary>
/// Detects a fullscreen window on the island's monitor from window events, without polling. Location events are
/// limited to the foreground process because system-wide they fire on every caret and cursor move.
/// Create, use and dispose on one thread with a message loop.
/// </summary>
public sealed unsafe partial class FullscreenWatcher : IDisposable
{
    private const uint Foreground = 0x3, MoveSizeEnd = 0xB, MinimizeEnd = 0x17,
        Destroy = 0x8001, Hide = 0x8003, LocationChange = 0x800B;
    private static FullscreenWatcher? s_instance;
    private readonly Func<nint> _monitor;
    private readonly nint _foregroundHook, _minimizeHook;
    private nint _locationHook, _goneHook, _front, _fullscreenWindow;
    private bool _isFullscreen;

    [LibraryImport("user32.dll")] private static partial nint SetWinEventHook(uint min, uint max, nint module, delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void> proc, uint pid, uint tid, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnhookWinEvent(nint hook);

    public FullscreenWatcher(Func<nint> monitor)
    {
        (_monitor, s_instance) = (monitor, this);
        _foregroundHook = SetWinEventHook(Foreground, Foreground, 0, &OnEvent, 0, 0, 0);
        _minimizeHook = SetWinEventHook(MoveSizeEnd, MinimizeEnd, 0, &OnEvent, 0, 0, 0);
        Watch(Win32.GetForegroundWindow()); // the state itself is only read by Evaluate, once somebody listens to Changed
    }

    public event Action<bool>? Changed;
    /// <summary>Another application came to the front. Some topmost windows push others down when they do.</summary>
    public event Action<nint>? ForegroundChanged;
    public event Action<Exception>? Failed;

    [UnmanagedCallersOnly]
    private static void OnEvent(nint hook, uint evt, nint hwnd, int obj, int child, uint thread, uint time)
    {
        if (s_instance is not { } self || obj != 0) return;
        try { self.Handle(evt, hwnd); }
        catch (Exception e) { self.Failed?.Invoke(e); } // an exception must not cross into native code
    }

    private void Handle(uint evt, nint hwnd)
    {
        if (evt == Foreground)
        {
            // GetForegroundWindow can still be 0 at this moment, and no other event would follow.
            Watch(hwnd);
            Evaluate();
            ForegroundChanged?.Invoke(hwnd);
        }
        else if (evt is >= Destroy and <= Hide)
        {
            // When the last window closes nothing comes to the front, so there is no foreground event.
            if (hwnd == _fullscreenWindow || hwnd == _front) Evaluate();
        }
        else if (evt != LocationChange || hwnd == _front || hwnd == _fullscreenWindow) Evaluate();
    }

    private void Watch(nint window)
    {
        // While our own panel is in front, keep watching the application behind it.
        if (Win32.GetWindowThreadProcessId(window, out var pid) != 0 && pid != Environment.ProcessId)
        {
            _front = window;
            foreach (var hook in new[] { _locationHook, _goneHook }) if (hook != 0) UnhookWinEvent(hook);
            _locationHook = SetWinEventHook(LocationChange, LocationChange, 0, &OnEvent, pid, 0, 0);
            _goneHook = SetWinEventHook(Destroy, Hide, 0, &OnEvent, pid, 0, 0);
        }
    }

    public void Evaluate()
    {
        // The last window in front that is not ours: our own panel before a game must not count as leaving fullscreen.
        var (foreground, monitor) = (_front, _monitor());
        // Nor does a click on another monitor.
        if (_fullscreenWindow != 0 && Monitors.MonitorFromWindow(foreground, 0) != monitor) foreground = _fullscreenWindow;
        var now = IsFullscreen(foreground, monitor);
        _fullscreenWindow = now ? foreground : 0;
        if (now == _isFullscreen) return;
        _isFullscreen = now;
        Changed?.Invoke(now);
    }

    public static bool IsFullscreen(nint hwnd, nint monitor)
    {
        if (hwnd == 0 || monitor == 0 || !Win32.IsWindowVisible(hwnd) || Monitors.MonitorFromWindow(hwnd, 0) != monitor) return false;
        if (Win32.ClassName(hwnd) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "XamlExplorerHostIslandWindow") return false;
        if (Win32.DwmGetWindowAttribute(hwnd, 14, out var cloaked, 4) == 0 && cloaked != 0) return false;
        if (!Win32.GetWindowRect(hwnd, out var w) || Monitors.BoundsOf(monitor) is not { } m) return false;
        var covers = w.Left <= m.Left && w.Top <= m.Top && w.Right >= m.Right && w.Bottom >= m.Bottom;
        // A maximized window also covers the monitor when the taskbar hides itself; it still has a caption.
        return covers && (Win32.GetWindowLongPtr(hwnd, Win32.GWL_STYLE) & Win32.WS_CAPTION) != Win32.WS_CAPTION;
    }

    public void Dispose()
    {
        s_instance = null;
        foreach (var hook in new[] { _foregroundHook, _minimizeHook, _locationHook, _goneHook }) if (hook != 0) UnhookWinEvent(hook);
    }
}
