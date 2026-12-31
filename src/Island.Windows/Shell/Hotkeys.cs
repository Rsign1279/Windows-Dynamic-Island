using System.Runtime.InteropServices;
using Island.Core.Platform;

namespace Island.Windows.Shell;

/// <summary>Global hotkeys on the overlay window. Call from the thread that owns the window.</summary>
public sealed partial class Hotkeys(nint hwnd, ILog log) : IDisposable
{
    private const uint NoRepeat = 0x4000;
    private readonly Dictionary<int, (HotkeyGesture Gesture, Action Action)> _active = [];
    private int _nextId = 1;

    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnregisterHotKey(nint hwnd, int id);

    /// <summary>Replaces all hotkeys. Returns the ones that are invalid or already taken by another application.</summary>
    public IReadOnlyList<string> Apply(IEnumerable<(string Text, Action Action)> hotkeys)
    {
        Clear();
        var failed = new List<string>();
        foreach (var (text, action) in hotkeys)
        {
            if (text.Length == 0) continue;
            if (HotkeyGesture.Parse(text) is { } g && RegisterHotKey(hwnd, _nextId, (uint)g.Modifiers | NoRepeat, (uint)g.VirtualKey)) _active[_nextId++] = (g, action);
            else
            {
                failed.Add(text);
                log.Info("hotkeys", $"not registered: {text}");
            }
        }
        return failed;
    }

    /// <summary>Whether a gesture could be registered: true for one of ours, false when another application holds it.</summary>
    public bool IsAvailable(HotkeyGesture g)
    {
        if (_active.Values.Any(a => a.Gesture == g)) return true;
        const int probe = 0xBFFF;
        if (!RegisterHotKey(hwnd, probe, (uint)g.Modifiers | NoRepeat, (uint)g.VirtualKey)) return false;
        UnregisterHotKey(hwnd, probe);
        return true;
    }

    public void OnHotkey(int id) { if (_active.TryGetValue(id, out var a)) a.Action(); }

    private void Clear()
    {
        foreach (var id in _active.Keys) UnregisterHotKey(hwnd, id);
        _active.Clear();
        _nextId = 1;
    }

    public void Dispose() => Clear();
}
