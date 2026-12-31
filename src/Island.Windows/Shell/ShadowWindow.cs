using System.Runtime.InteropServices;

namespace Island.Windows.Shell;

/// <summary>
/// Soft shadow under expanded panels, in its own layered window that ignores all input. It is separate because the
/// island's window region would clip a shadow, and a region large enough for one would swallow clicks around the island.
/// </summary>
public sealed unsafe partial class ShadowWindow : IDisposable
{
    public const int MarginDip = 28;
    private const double Strength = 0.42;

    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFO { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPpm, YPpm, ClrUsed, ClrImportant, Colors; }
    [StructLayout(LayoutKind.Sequential)] private struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint CreateWindowEx(uint ex, string cls, string? name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UpdateLayeredWindow(nint hwnd, nint dst, Win32.POINT* pos, Win32.SIZE* size, nint src, Win32.POINT* srcPos, uint key, BLENDFUNCTION* blend, uint flags);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint dc, nint obj);
    [LibraryImport("gdi32.dll")] private static partial nint CreateDIBSection(nint dc, in BITMAPINFO info, uint usage, out byte* bits, nint section, uint offset);

    private readonly nint _hwnd;
    private bool _visible;
    private (int, int, double, double) _drawn;

    public ShadowWindow() => _hwnd = CreateWindowEx(
        (uint)(Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOPMOST),
        "Static", null, unchecked((uint)Win32.WS_POPUP), 0, 0, 1, 1, 0, 0, 0, 0);

    /// <summary>Draws the shadow for a settled island, in physical pixels, directly below <paramref name="above"/>.</summary>
    public void Show(Win32.RECT island, double radius, double scale, nint above)
    {
        if (_hwnd == 0) return;
        var margin = (int)Math.Ceiling(MarginDip * scale);
        var drop = 6 * scale; // light comes from above
        var size = new Win32.SIZE { CX = island.Width + 2 * margin, CY = island.Height + 2 * margin };
        var pos = new Win32.POINT { X = island.Left - margin, Y = island.Top - margin };
        // A layered window keeps its picture while hidden, and most morphs end at a size that was just drawn.
        if (_drawn == (size.CX, size.CY, radius, scale))
        {
            Win32.SetWindowPos(_hwnd, above, pos.X, pos.Y, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
            _visible = true;
            return;
        }
        var info = new BITMAPINFO { Size = 40, Width = size.CX, Height = -size.CY, Planes = 1, BitCount = 32 };
        var dc = CreateCompatibleDC(0);
        var bitmap = CreateDIBSection(dc, info, 0, out var bits, 0, 0);
        if (bitmap != 0)
        {
            var old = SelectObject(dc, bitmap);
            Paint(bits, size.CX, size.CY, margin, drop, radius);
            var blend = new BLENDFUNCTION { Alpha = 255, Format = 1 };
            var origin = default(Win32.POINT);
            _drawn = UpdateLayeredWindow(_hwnd, 0, &pos, &size, dc, &origin, 0, &blend, 2) ? (size.CX, size.CY, radius, scale) : default;
            SelectObject(dc, old);
            DeleteDC(dc);
            Win32.DeleteObject(bitmap);
            Win32.SetWindowPos(_hwnd, above, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
            _visible = true;
        }
        else DeleteDC(dc);
    }

    public void Hide()
    {
        if (!_visible) return;
        _visible = false;
        Win32.ShowWindow(_hwnd, 0);
    }

    /// <summary>Premultiplied black whose alpha falls off smoothly with the distance to the rounded rectangle.</summary>
    private static void Paint(byte* bits, int w, int h, int margin, double drop, double radius)
    {
        double hw = w / 2.0 - margin, hh = h / 2.0 - margin, reach = margin - drop;
        radius = Math.Min(radius, Math.Min(hw, hh));
        for (var y = 0; y < h; y++)
        {
            var qy = Math.Abs(y + 0.5 - h / 2.0 - drop) - hh + radius;
            var row = (uint*)(bits + (long)y * w * 4);
            for (var x = 0; x < (w + 1) / 2; x++)
            {
                var qx = Math.Abs(x + 0.5 - w / 2.0) - hw + radius;
                double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
                var distance = Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0) - radius;
                var t = Math.Clamp(1 - distance / reach, 0, 1);
                row[x] = row[w - 1 - x] = (uint)(255 * Strength * t * t * t) << 24;
            }
        }
    }

    public void Dispose() => DestroyWindow(_hwnd);
}
