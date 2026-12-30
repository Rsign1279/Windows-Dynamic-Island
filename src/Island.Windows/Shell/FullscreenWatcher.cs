using System.Runtime.InteropServices;

namespace Island.Windows.Shell;

/// <summary>
/// Detects a fullscreen window on the island's monitor from window events, without polling. Location events are
/// limited to the foreground process because system-wide they fire on every caret and cursor move.
/// Create, use and dispose on one thread with a message loop.
/// </summary>
public sealed unsafe partial class FullscreenWatcher : IDisposable
{
    private const uint Foreground = 0x3, MoveSizeEnd = 0xB, MinimizeEnd = 0x17, LocationChange = 0x800B;
    private static FullscreenWatcher? s_instance;
    private readonly Func<nint> _monitor;
    private readonly nint _foregroundHook, _minimizeHook;
    private nint _locationHook;
    private bool _isFullscreen;

    [LibraryImport("user32.dll")] private static partial nint SetWinEventHook(uint min, uint max, nint module, delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void> proc, uint pid, uint tid, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnhookWinEvent(nint hook);

    public FullscreenWatcher(Func<nint> monitor)
    {
        (_monitor, s_instance) = (monitor, this);
        _foregroundHook = SetWinEventHook(Foreground, Foreground, 0, &OnEvent, 0, 0, 0);
        _minimizeHook = SetWinEventHook(MoveSizeEnd, MinimizeEnd, 0, &OnEvent, 0, 0, 0);
        OnForeground();
    }

    public event Action<bool>? Changed;
    /// <summary>Another application came to the front. Some topmost windows push others down when they do.</summary>
    public event Action? ForegroundChanged;

    [UnmanagedCallersOnly]
    private static void OnEvent(nint hook, uint evt, nint hwnd, int obj, int child, uint thread, uint time)
    {
        if (s_instance is not { } self || obj != 0) return;
        if (evt == Foreground) self.OnForeground();
        else if (evt != LocationChange || hwnd == Win32.GetForegroundWindow()) self.Evaluate();
    }

    private void OnForeground()
    {
        if (_locationHook != 0) UnhookWinEvent(_locationHook);
        _locationHook = 0;
        if (Win32.GetWindowThreadProcessId(Win32.GetForegroundWindow(), out var pid) != 0 && pid != Environment.ProcessId)
            _locationHook = SetWinEventHook(LocationChange, LocationChange, 0, &OnEvent, pid, 0, 0);
        Evaluate();
        ForegroundChanged?.Invoke();
    }

    public void Evaluate()
    {
        var foreground = Win32.GetForegroundWindow();
        // Our own panel in front of a game must not count as leaving fullscreen.
        if (Win32.GetWindowThreadProcessId(foreground, out var pid) != 0 && pid == Environment.ProcessId) return;
        var now = IsFullscreen(foreground, _monitor());
        if (now == _isFullscreen) return;
        _isFullscreen = now;
        Changed?.Invoke(now);
    }

    public static bool IsFullscreen(nint hwnd, nint monitor)
    {
        if (hwnd == 0 || monitor == 0 || !Win32.IsWindowVisible(hwnd) || Monitors.MonitorFromWindow(hwnd, 0) != monitor) return false;
        if (Win32.ClassName(hwnd) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "XamlExplorerHostIslandWindow") return false;
        if (Win32.DwmGetWindowAttribute(hwnd, 14, out var cloaked, 4) == 0 && cloaked != 0) return false;
        if (!Win32.GetWindowRect(hwnd, out var w) || Monitors.All().FirstOrDefault(m => m.Handle == monitor) is not { } m) return false;
        var covers = w.Left <= m.Bounds.Left && w.Top <= m.Bounds.Top && w.Right >= m.Bounds.Right && w.Bottom >= m.Bounds.Bottom;
        // A maximized window also covers the monitor when the taskbar hides itself; it still has a caption.
        return covers && (Win32.GetWindowLongPtr(hwnd, Win32.GWL_STYLE) & Win32.WS_CAPTION) != Win32.WS_CAPTION;
    }

    public void Dispose()
    {
        s_instance = null;
        foreach (var hook in new[] { _foregroundHook, _minimizeHook, _locationHook }) if (hook != 0) UnhookWinEvent(hook);
    }
}
