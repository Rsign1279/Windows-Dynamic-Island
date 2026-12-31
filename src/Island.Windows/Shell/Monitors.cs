using System.Runtime.InteropServices;

namespace Island.Windows.Shell;

/// <param name="Id">Device interface path. Survives reboots and re-plugging, unlike \\.\DISPLAYn.</param>
public sealed record MonitorInfo(string Id, string Name, nint Handle, Win32.RECT Bounds, Win32.RECT WorkArea, double Scale, bool IsPrimary);

public static unsafe partial class Monitors
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFOEX { public int Size; public Win32.RECT Monitor, Work; public uint Flags; public fixed char Device[32]; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAY_DEVICE { public int Size; public fixed char DeviceName[32]; public fixed char DeviceString[128]; public uint StateFlags; public fixed char DeviceID[128]; public fixed char DeviceKey[128]; }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(nint dc, nint clip, delegate* unmanaged<nint, nint, nint, nint, int> proc, nint data);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetMonitorInfo(nint monitor, ref MONITORINFOEX info);
    [LibraryImport("user32.dll", EntryPoint = "EnumDisplayDevicesW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool EnumDisplayDevices(char* device, uint index, ref DISPLAY_DEVICE dd, uint flags);
    [LibraryImport("shcore.dll")] private static partial int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [LibraryImport("user32.dll")] public static partial nint MonitorFromWindow(nint hwnd, uint flags);

    [UnmanagedCallersOnly]
    private static int Collect(nint monitor, nint dc, nint rect, nint data)
    {
        ((List<nint>)GCHandle.FromIntPtr(data).Target!).Add(monitor);
        return 1;
    }

    /// <summary>Connected monitors. Empty for a moment while displays are being reconfigured.</summary>
    public static IReadOnlyList<MonitorInfo> All()
    {
        var handles = new List<nint>();
        var gc = GCHandle.Alloc(handles);
        try { EnumDisplayMonitors(0, 0, &Collect, GCHandle.ToIntPtr(gc)); }
        finally { gc.Free(); }

        var result = new List<MonitorInfo>();
        foreach (var h in handles)
        {
            var mi = new MONITORINFOEX { Size = sizeof(MONITORINFOEX) };
            if (!GetMonitorInfo(h, ref mi)) continue;
            var dd = new DISPLAY_DEVICE { Size = sizeof(DISPLAY_DEVICE) };
            var source = new string(mi.Device);
            var (id, name) = EnumDisplayDevices(mi.Device, 0, ref dd, 1) ? (new string(dd.DeviceID), new string(dd.DeviceString)) : (source, "");
            var scale = GetDpiForMonitor(h, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1.0;
            var primary = (mi.Flags & 1) != 0;
            var label = $"Display {result.Count + 1}{(name.Length > 0 ? $" ({name})" : "")}{(primary ? ", primary" : "")}";
            result.Add(new(id.Length > 0 ? id : source, label, h, mi.Monitor, mi.Work, scale, primary));
        }
        return result;
    }

    /// <summary>Cheap enough for window move events. Null when the monitor is gone.</summary>
    internal static Win32.RECT? BoundsOf(nint monitor)
    {
        var info = new MONITORINFOEX { Size = sizeof(MONITORINFOEX) };
        return GetMonitorInfo(monitor, ref info) ? info.Monitor : null;
    }

    /// <summary>The chosen monitor, or the primary while the chosen one is unplugged.</summary>
    public static MonitorInfo? Resolve(string? id)
    {
        var all = All();
        return all.FirstOrDefault(m => m.Id == id) ?? all.FirstOrDefault(m => m.IsPrimary) ?? all.FirstOrDefault();
    }
}
