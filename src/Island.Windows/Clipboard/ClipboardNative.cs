using System.Runtime.InteropServices;

namespace Island.Windows.Clipboard;

internal static unsafe partial class ClipboardNative
{
    public const uint CF_DIB = 8, CF_UNICODETEXT = 13, CF_HDROP = 15;
    public const uint WM_DESTROY = 0x0002, WM_TIMER = 0x0113, WM_CLIPBOARDUPDATE = 0x031D, WM_APP = 0x8000;
    public static readonly nint HWND_MESSAGE = -3;

    public delegate nint WindowProcedure(nint window, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct WindowClass
    {
        public uint Size, Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public char* MenuName, ClassName;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Message
    {
        public nint Window;
        public uint Id;
        public nint WParam, LParam;
        public uint Time;
        public int X, Y;
    }

    [LibraryImport("user32", EntryPoint = "RegisterClassExW", SetLastError = true)]
    public static partial ushort RegisterClassEx(WindowClass* definition);
    [LibraryImport("user32", EntryPoint = "UnregisterClassW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterClass(string name, nint instance);
    [LibraryImport("user32", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWindowEx(uint exStyle, string className, string? title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyWindow(nint window);
    [LibraryImport("user32", EntryPoint = "DefWindowProcW")]
    public static partial nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);
    [LibraryImport("user32", EntryPoint = "GetMessageW", SetLastError = true)]
    public static partial int GetMessage(Message* message, nint window, uint min, uint max);
    [LibraryImport("user32", EntryPoint = "DispatchMessageW")]
    public static partial nint DispatchMessage(Message* message);
    [LibraryImport("user32", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [LibraryImport("user32")]
    public static partial void PostQuitMessage(int code);
    [LibraryImport("user32")]
    public static partial nuint SetTimer(nint window, nuint id, uint milliseconds, nint callback);
    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool KillTimer(nint window, nuint id);

    [LibraryImport("user32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AddClipboardFormatListener(nint window);
    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RemoveClipboardFormatListener(nint window);
    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool OpenClipboard(nint window);
    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseClipboard();
    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EmptyClipboard();
    [LibraryImport("user32")]
    public static partial nint GetClipboardData(uint format);
    [LibraryImport("user32", SetLastError = true)]
    public static partial nint SetClipboardData(uint format, nint memory);
    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsClipboardFormatAvailable(uint format);
    [LibraryImport("user32", EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterClipboardFormat(string name);
    [LibraryImport("user32")]
    public static partial nint GetClipboardOwner();
    [LibraryImport("user32")]
    public static partial nint GetForegroundWindow();
    [LibraryImport("user32")]
    public static partial uint GetWindowThreadProcessId(nint window, out uint processId);
    [LibraryImport("shell32")]
    public static partial uint DragQueryFileW(nint drop, uint index, char* buffer, uint length);

    [LibraryImport("kernel32", EntryPoint = "GetModuleHandleW")]
    public static partial nint GetModuleHandle(nint name);
    [LibraryImport("kernel32")]
    public static partial nint GlobalAlloc(uint flags, nuint bytes);
    [LibraryImport("kernel32")]
    public static partial nint GlobalFree(nint memory);
    [LibraryImport("kernel32")]
    public static partial nuint GlobalSize(nint memory);
    [LibraryImport("kernel32")]
    public static partial void* GlobalLock(nint memory);
    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GlobalUnlock(nint memory);

    [LibraryImport("kernel32")]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);
    [LibraryImport("kernel32", EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(nint process, uint flags, char* name, ref uint length);
    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    /// <summary>Executable file name of the process that owns a window, or null.</summary>
    public static string? ExecutableName(nint window)
    {
        const uint QueryLimitedInformation = 0x1000;
        if (window == 0 || GetWindowThreadProcessId(window, out var id) == 0) return null;
        var process = OpenProcess(QueryLimitedInformation, false, id);
        if (process == 0) return null;
        try
        {
            var buffer = stackalloc char[1024];
            uint length = 1024;
            return QueryFullProcessImageName(process, 0, buffer, ref length) ? Path.GetFileName(new string(buffer, 0, (int)length)) : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }
}
