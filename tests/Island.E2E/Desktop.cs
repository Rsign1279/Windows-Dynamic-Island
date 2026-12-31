using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Island.E2E;

/// <summary>Real mouse, keyboard, screen capture and UI Automation.</summary>
internal static partial class Desktop
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public int Type; public UNION U; }
    [StructLayout(LayoutKind.Explicit)] private struct UNION { [FieldOffset(0)] public MOUSE M; [FieldOffset(0)] public KEY K; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSE { public int Dx, Dy; public uint Data, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KEY { public ushort Vk, Scan; public uint Flags, Time; public nint Extra; }

    [LibraryImport("user32.dll", SetLastError = true)] private static partial uint SendInput(uint count, [In] INPUT[] inputs, int size);
    [LibraryImport("user32.dll")] public static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] public static partial nint WindowFromPoint(POINT p);
    [LibraryImport("user32.dll")] public static partial nint GetAncestor(nint h, uint flags);
    [LibraryImport("user32.dll")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetForegroundWindow(nint h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindowVisible(nint h);
    [LibraryImport("user32.dll")] public static partial uint GetWindowThreadProcessId(nint h, out uint pid);
    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)] public static partial nint FindWindow(string? cls, string? title);
    [LibraryImport("user32.dll")] private static partial int GetWindowRgnBox(nint h, out RECT r);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; public readonly int W => R - L; public readonly int H => B - T; }

    public static int ScreenWidth => GetSystemMetrics(0);
    public static int ScreenHeight => GetSystemMetrics(1);

    public static void Move(int x, int y) => Send(Mouse(0x8001, (int)(x * 65535L / (ScreenWidth - 1)), (int)(y * 65535L / (ScreenHeight - 1))));
    public static void Down() => Send(Mouse(2));
    public static void Up() => Send(Mouse(4));
    public static void Click(int x, int y) { Move(x, y); Thread.Sleep(40); Down(); Thread.Sleep(30); Up(); }
    public static void Glide(int x0, int y0, int x1, int y1, int steps = 25, int ms = 12)
    {
        for (var i = 1; i <= steps; i++) { Move(x0 + (x1 - x0) * i / steps, y0 + (y1 - y0) * i / steps); Thread.Sleep(ms); }
    }
    private static INPUT Mouse(uint flags, int x = 0, int y = 0) => new() { Type = 0, U = new() { M = new() { Dx = x, Dy = y, Flags = flags } } };
    private static INPUT Key(ushort vk, bool up) => new() { Type = 1, U = new() { K = new() { Vk = vk, Flags = up ? 2u : 0 } } };
    private static void Send(params INPUT[] i) => SendInput((uint)i.Length, i, Marshal.SizeOf<INPUT>());

    public static void Press(params ushort[] chord) => Send([.. chord.Select(k => Key(k, false)), .. chord.Reverse().Select(k => Key(k, true))]);
    public static void Type(string text)
    {
        foreach (var c in text)
        {
            Send(new INPUT { Type = 1, U = new() { K = new() { Scan = c, Flags = 4 } } }, new INPUT { Type = 1, U = new() { K = new() { Scan = c, Flags = 6 } } });
            Thread.Sleep(15);
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessage(nint h, uint m, nint w, nint l);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindowAsync(nint h, int command);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsIconic(nint h);
    public static void Minimize(nint h) => ShowWindowAsync(h, 6);
    public static void CloseWindow(nint h) => PostMessage(h, 0x10, 0, 0);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")] private static unsafe partial int GetClassName(nint h, char* text, int max);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint state);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint h, int index);
    [ThreadStatic] private static List<nint>? t_windows;
    [UnmanagedCallersOnly] private static int Collect(nint h, nint state) { t_windows!.Add(h); return 1; }

    /// <summary>The window that has the keyboard.</summary>
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AttachThreadInput(uint from, uint to, [MarshalAs(UnmanagedType.Bool)] bool attach);
    [LibraryImport("kernel32.dll")] private static partial uint GetCurrentThreadId();

    /// <summary>Moves the front to a window, which Windows allows only to the program in front, or to one that shares its input.</summary>
    public static bool BringToFront(nint window)
    {
        uint self = GetCurrentThreadId(), front = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var attached = AttachThreadInput(self, front, true);
        SetForegroundWindow(window);
        if (attached) AttachThreadInput(self, front, false);
        return GetForegroundWindow() == window;
    }

    public static string Foreground()
    {
        var window = GetForegroundWindow();
        GetWindowThreadProcessId(window, out var pid);
        try { return $"{ClassOf(window)} of {Process.GetProcessById((int)pid).ProcessName}"; } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return "nothing"; }
    }
    public static unsafe string ClassOf(nint h) { var b = stackalloc char[128]; return new(b, 0, GetClassName(h, b, 128)); }

    /// <summary>Ordinary windows with a title bar that belong to neither the shell, the island nor this test.</summary>
    public static unsafe List<nint> OtherWindows(int? island)
    {
        t_windows = [];
        EnumWindows(&Collect, 0);
        return [.. t_windows.Where(h => IsWindowVisible(h) && !IsIconic(h) && (GetWindowLongPtr(h, -16) & 0xC00000) == 0xC00000
            && ClassOf(h) is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow" or "ApplicationFrameWindow")
            && GetWindowThreadProcessId(h, out var pid) != 0 && pid != island && pid != Environment.ProcessId)];
    }

    /// <summary>The clipboard needs an STA thread.</summary>
    private static T Sta<T>(Func<T> f)
    {
        T result = default!; Exception? error = null;
        var t = new Thread(() => { try { result = f(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
        return error is null ? result : throw error;
    }
    public static void SetClipboard(string text) => Sta(() => { System.Windows.Forms.Clipboard.SetText(text); return 0; });
    public static string GetClipboard() => Sta(System.Windows.Forms.Clipboard.GetText);

    public static nint WindowAt(int x, int y) => GetAncestor(WindowFromPoint(new() { X = x, Y = y }), 2);

    /// <summary>The island's visible bounds on screen: its window region, which follows the black shape.</summary>
    public static RECT RegionOf(nint h)
    {
        GetWindowRect(h, out var w); GetWindowRgnBox(h, out var r);
        return new() { L = w.L + r.L, T = w.T + r.T, R = w.L + r.R, B = w.T + r.B };
    }

    public static Bitmap Capture(int x, int y, int w, int h)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(x, y, 0, 0, bmp.Size);
        return bmp;
    }

    public static bool WaitFor(Func<bool> condition, double seconds = 5)
    {
        var sw = Stopwatch.StartNew();
        do
        {
            try { if (condition()) return true; }
            catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException) { }
            Thread.Sleep(50);
        } while (sw.Elapsed.TotalSeconds < seconds);
        return false;
    }

    public static AutomationElement? Find(nint hwnd, Func<AutomationElement.AutomationElementInformation, bool> match)
    {
        try
        {
            return AutomationElement.FromHandle(hwnd).FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>()
                .FirstOrDefault(e => { try { return match(e.Current); } catch (ElementNotAvailableException) { return false; } });
        }
        catch (Exception e) when (e is ElementNotAvailableException or COMException) { return null; }
    }

    public static AutomationElement? ByName(nint hwnd, string name) => Find(hwnd, i => i.Name == name && !i.IsOffscreen);
    public static bool Shows(nint hwnd, string text) => Find(hwnd, i => i.Name.Contains(text, StringComparison.Ordinal) && !i.IsOffscreen) is not null;

    public static IEnumerable<string> Texts(nint hwnd) => AutomationElement.FromHandle(hwnd).FindAll(TreeScope.Descendants, Condition.TrueCondition)
        .Cast<AutomationElement>().Select(e => { try { return $"{e.Current.ControlType.ProgrammaticName.Replace("ControlType.", "")}:{e.Current.Name}{(e.Current.IsOffscreen ? " (offscreen)" : "")}"; } catch (ElementNotAvailableException) { return ""; } })
        .Where(t => t.Length > 0 && !t.EndsWith(':'));

    /// <summary>Clicks the middle of an element with the real mouse, so hit testing is part of the test.</summary>
    public static bool ClickOn(nint hwnd, string name)
    {
        if (ByName(hwnd, name) is not { } e) return false;
        var r = e.Current.BoundingRectangle;
        if (r.IsEmpty) return false;
        Click((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
        return true;
    }
}
