using System.Runtime.InteropServices;
using Island.Hook;

namespace Island.Windows.Agents;

/// <summary>Finds the terminal or editor window that an agent runs in.</summary>
public static partial class HostWindowFinder
{
    private static readonly Lock ConsoleGate = new();

    /// <summary>
    /// Brings the window forward. False when there is none, or when Windows does not let this process change the
    /// foreground window, which it only does right after user input. Cannot select a tab inside the window.
    /// </summary>
    /// <param name="titleHint">Chooses between several windows of one program; editors have the project name in the title.</param>
    public static bool Focus(int? agentPid, string? titleHint = null)
    {
        var window = agentPid is { } pid ? Find(pid, titleHint) : 0;
        if (window == 0) return false;
        if (IsIconic(window)) ShowWindowAsync(window, 9 /* SW_RESTORE */);
        return SetForegroundWindow(window);
    }

    internal static nint Find(int agentPid, string? titleHint)
    {
        if (ConsoleWindow(agentPid) is var console and not 0) return console;
        foreach (var node in ProcessTree.Ancestors(agentPid))
        {
            // The shell starts most programs; its own windows are folders and the desktop.
            if (node.Name.Equals("explorer", StringComparison.OrdinalIgnoreCase)) break;
            var windows = WindowsOf(node.Pid);
            if (windows.Count > 0)
                return windows.Find(w => !string.IsNullOrEmpty(titleHint) && Title(w).Contains(titleHint, StringComparison.OrdinalIgnoreCase)) is var match and not 0
                    ? match : windows[0];
        }
        return 0;
    }

    /// <summary>
    /// The window of the process's console: a classic console, or the Windows Terminal window that owns the pseudo console.
    /// That terminal is not a parent of the process when it was opened as the default terminal. Zero for other hosts.
    /// </summary>
    private static nint ConsoleWindow(int pid)
    {
        lock (ConsoleGate)
        {
            // While attached, Ctrl+C in that console would end this process as well.
            SetConsoleCtrlHandler(0, true);
            try
            {
                // Fails when this process has a console of its own, or runs with fewer rights than the agent.
                if (!AttachConsole((uint)pid)) return 0;
                var window = GetConsoleWindow();
                FreeConsole();
                var root = window == 0 ? 0 : GetAncestor(window, 3 /* GA_ROOTOWNER */);
                return root != 0 && IsWindowVisible(root) && ClassName(root) != "PseudoConsoleWindow" ? root : 0;
            }
            finally { SetConsoleCtrlHandler(0, false); }
        }
    }

    /// <summary>Main windows, topmost first.</summary>
    private static List<nint> WindowsOf(int pid)
    {
        var found = new List<nint>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner == pid && IsWindowVisible(window) && GetWindow(window, 4 /* GW_OWNER */) == 0 && GetWindowTextLength(window) > 0
                && ClassName(window) != "PseudoConsoleWindow")
                found.Add(window);
            return true;
        }, 0);
        return found;
    }

    internal static unsafe string Title(nint window)
    {
        var buffer = stackalloc char[512];
        return new(buffer, 0, GetWindowText(window, buffer, 512));
    }

    private static unsafe string ClassName(nint window)
    {
        var buffer = stackalloc char[257]; // 256 is the longest class name.
        return new(buffer, 0, GetClassName(window, buffer, 257));
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool EnumWindowsCallback(nint window, nint parameter);

    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumWindows(EnumWindowsCallback callback, nint parameter);
    [LibraryImport("user32")] private static partial uint GetWindowThreadProcessId(nint window, out int pid);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindowVisible(nint window);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsIconic(nint window);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindowAsync(nint window, int command);
    [LibraryImport("user32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32")] private static partial nint GetWindow(nint window, uint relation);
    [LibraryImport("user32")] private static partial nint GetAncestor(nint window, uint kind);
    [LibraryImport("user32", EntryPoint = "GetWindowTextLengthW")] private static partial int GetWindowTextLength(nint window);
    [LibraryImport("user32", EntryPoint = "GetWindowTextW")] private static unsafe partial int GetWindowText(nint window, char* text, int size);
    [LibraryImport("user32", EntryPoint = "GetClassNameW")] private static unsafe partial int GetClassName(nint window, char* name, int size);
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AttachConsole(uint pid);
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool FreeConsole();
    [LibraryImport("kernel32")] private static partial nint GetConsoleWindow();
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleCtrlHandler(nint handler, [MarshalAs(UnmanagedType.Bool)] bool add);
}
