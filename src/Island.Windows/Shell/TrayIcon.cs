using System.Runtime.InteropServices;

namespace Island.Windows.Shell;

/// <summary>Notification-area icon: the way to reach settings and quit when the island is hidden.</summary>
public sealed unsafe partial class TrayIcon : IDisposable
{
    public const uint Message = Win32.WM_APP + 1;
    private const uint Add = 0, Modify = 1, Delete = 2, SetVersion = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONDATA
    {
        public int Size; public nint Hwnd; public uint Id, Flags, CallbackMessage; public nint Icon; public fixed char Tip[128];
        public uint State, StateMask; public fixed char Info[256]; public uint Version; public fixed char InfoTitle[64]; public uint InfoFlags; public Guid Guid; public nint BalloonIcon;
    }

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool NotifyIcon(uint message, in NOTIFYICONDATA data);
    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)] private static partial uint ExtractIconEx(string file, int index, nint large, out nint small, uint count);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyIcon(nint icon);
    [LibraryImport("user32.dll")] private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyMenu(nint menu);
    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AppendMenu(nint menu, uint flags, nuint id, string? text);
    [LibraryImport("user32.dll")] private static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint tpm);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessage(nint hwnd, uint msg, nint w, nint l);

    private readonly nint _hwnd, _icon;
    private readonly Action _open;
    private readonly Func<IReadOnlyList<(string Text, bool Checked, Action Action)>> _menu;

    public TrayIcon(nint hwnd, Action open, Func<IReadOnlyList<(string Text, bool Checked, Action Action)>> menu)
    {
        (_hwnd, _open, _menu) = (hwnd, open, menu);
        ExtractIconEx(Environment.ProcessPath!, 0, 0, out _icon, 1);
        Show();
    }

    /// <summary>Also called when Explorer restarts, because the new taskbar has forgotten the icon.</summary>
    public void Show()
    {
        var d = Data();
        d.Flags = 1 | 2 | 4 | 0x80; // message, icon, tip, show tip
        (d.CallbackMessage, d.Icon, d.Version) = (Message, _icon, 4);
        "ISLAND".AsSpan().CopyTo(new Span<char>(d.Tip, 127));
        if (NotifyIcon(Add, d) || NotifyIcon(Modify, d)) NotifyIcon(SetVersion, d);
    }

    private NOTIFYICONDATA Data() => new() { Size = sizeof(NOTIFYICONDATA), Hwnd = _hwnd, Id = 1 };

    public void OnMessage(nint w, nint l)
    {
        switch ((int)(l & 0xFFFF))
        {
            case 0x400 or 0x401: _open(); break; // NIN_SELECT, NIN_KEYSELECT
            case 0x7B: ShowMenu((short)(w & 0xFFFF), (short)((w >> 16) & 0xFFFF)); break; // WM_CONTEXTMENU
        }
    }

    private void ShowMenu(int x, int y)
    {
        var items = _menu();
        var menu = CreatePopupMenu();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Text == "-") AppendMenu(menu, 0x800, 0, null);
            else AppendMenu(menu, items[i].Checked ? 8u : 0, (nuint)(i + 1), items[i].Text);
        }
        Win32.SetForegroundWindow(_hwnd); // otherwise the menu does not close when clicking elsewhere
        var chosen = TrackPopupMenuEx(menu, 0x100 | 0x2, x, y, _hwnd, 0); // return the command, right button
        PostMessage(_hwnd, 0, 0, 0);
        DestroyMenu(menu);
        if (chosen > 0) items[chosen - 1].Action();
    }

    public void Dispose()
    {
        NotifyIcon(Delete, Data());
        if (_icon != 0) DestroyIcon(_icon);
    }
}
