using System.Runtime.InteropServices;
using Island.Windows.Shell;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;

namespace Island.App.Shell;

/// <summary>A rounded rectangle in DIPs, relative to the overlay's canvas.</summary>
internal readonly record struct RegionShape(double X, double Y, double Width, double Height, double Radius);

/// <summary>
/// The transparent, borderless, topmost window. Its size never changes with the island; instead a window region
/// follows the island's shape, so Windows itself routes every click outside it to whatever is underneath.
/// </summary>
internal sealed unsafe class OverlayWindow
{
    public const double CanvasWidth = 760, CanvasHeight = 620, TopInset = 2;
    private static OverlayWindow? s_instance;
    private static readonly nint ClearBrush = Win32.CreateSolidBrush(0);

    private readonly Window _window = new();
    private RegionShape[] _region = [];
    private Win32.RECT _regionBox;
    private bool _activatable;

    public OverlayWindow(FrameworkElement content)
    {
        s_instance = this;
        var presenter = OverlappedPresenter.Create();
        (presenter.IsResizable, presenter.IsMaximizable, presenter.IsMinimizable) = (false, false, false);
        presenter.SetBorderAndTitleBar(false, false);
        _window.AppWindow.SetPresenter(presenter);
        _window.AppWindow.IsShownInSwitchers = false;
        _window.Title = "ISLAND";
        _window.Content = content;
        _window.SystemBackdrop = new TransparentBackdrop();
        Hwnd = WindowNative.GetWindowHandle(_window);

        Win32.SetWindowSubclass(Hwnd, &WndProc, 1, 0);
        var style = Win32.GetWindowLongPtr(Hwnd, Win32.GWL_STYLE);
        Win32.SetWindowLongPtr(Hwnd, Win32.GWL_STYLE, (nint)((style & ~Win32.WS_OVERLAPPEDWINDOW) | Win32.WS_POPUP));
        SetActivatable(false);
        // Windows 11 would otherwise draw its own border and corner rounding around the canvas.
        Win32.DwmSetWindowAttribute(Hwnd, 34, unchecked((int)0xFFFFFFFE), 4);
        Win32.DwmSetWindowAttribute(Hwnd, 33, 1, 4);
        var blur = new Win32.BlurBehind { Flags = 3, Enable = 1, Region = Win32.CreateRectRgn(-2, -2, -1, -1) };
        Win32.DwmEnableBlurBehindWindow(Hwnd, blur);
        Win32.DeleteObject(blur.Region);
        Win32.SetWindowPos(Hwnd, 0, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_FRAMECHANGED);

        _window.Activated += (_, e) => ActiveChanged?.Invoke(e.WindowActivationState != WindowActivationState.Deactivated);
    }

    public nint Hwnd { get; }
    public Window Window => _window;
    public bool IsVisible { get; private set; }
    /// <summary>Physical pixels per canvas DIP, including the user's size setting.</summary>
    public double PixelScale { get; private set; } = 1;
    public Win32.RECT Bounds { get; private set; }
    public event Action<bool>? ActiveChanged;
    /// <summary>Messages the shell cares about. Return a value to stop further handling.</summary>
    public Func<uint, nint, nint, nint?>? MessageHook { get; set; }

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint msg, nint w, nint l, nuint id, nuint data)
    {
        try
        {
            switch ((int)msg)
            {
                case Win32.WM_ERASEBKGND: // zero alpha; the default would paint the theme's background color
                    Win32.GetClientRect(hwnd, out var rect);
                    Win32.FillRect(w, rect, ClearBrush);
                    return 1;
                case Win32.WM_NCCALCSIZE when w != 0:
                    return 0; // the whole window is client area, so there is no frame strip at the top
                case Win32.WM_MOUSEACTIVATE when s_instance is { _activatable: false }:
                    return 3; // MA_NOACTIVATE
            }
            if (s_instance?.MessageHook?.Invoke(msg, w, l) is { } handled) return handled;
        }
        catch (Exception e)
        {
            App.Fatal("window", e); // an exception must not cross into native code
        }
        return Win32.DefSubclassProc(hwnd, msg, w, l);
    }

    public void Place(MonitorInfo monitor, double userScale, double offsetX, double offsetY)
    {
        PixelScale = monitor.Scale * userScale;
        int width = Px(CanvasWidth), height = Px(CanvasHeight);
        var area = monitor.WorkArea;
        // Keep the island's center on the monitor whatever the offset says.
        var center = Math.Clamp((area.Left + area.Right) / 2 + (int)(offsetX * monitor.Scale), area.Left + Px(80), Math.Max(area.Left + Px(80), area.Right - Px(80)));
        var top = area.Top + (int)Math.Round(Math.Min(offsetY * monitor.Scale, area.Height / 2.0)) - Px(TopInset);
        Bounds = new(center - width / 2, top, center - width / 2 + width, top + height);
        Win32.SetWindowPos(Hwnd, 0, Bounds.Left, top, width, height, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        ApplyRegion();
    }

    public int Px(double dip) => (int)Math.Round(dip * PixelScale);

    public void SetTopmost(bool topmost) => Win32.SetWindowPos(Hwnd, topmost ? Win32.HWND_TOPMOST : Win32.HWND_NOTOPMOST, 0, 0, 0, 0,
        Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);

    public void SetVisible(bool visible)
    {
        if (visible == IsVisible) return;
        IsVisible = visible;
        Win32.ShowWindow(Hwnd, visible ? 4 : 0); // SW_SHOWNOACTIVATE
    }

    /// <summary>Limits drawing and input to these shapes.</summary>
    public void SetRegion(params RegionShape[] shapes)
    {
        if (shapes.AsSpan().SequenceEqual(_region)) return;
        _region = shapes;
        ApplyRegion();
    }

    /// <summary>Whether Windows has the region that was last asked for.</summary>
    public bool IsRegionInPlace => Win32.GetWindowRgnBox(Hwnd, out var actual) != 0 && actual.Equals(_regionBox);

    public void ApplyRegion()
    {
        var total = Win32.CreateRectRgn(0, 0, 0, 0);
        foreach (var s in _region)
        {
            // One pixel of slack keeps the antialiased edge; GDI excludes the right and bottom edge, hence the second.
            int l = (int)Math.Floor(s.X * PixelScale) - 1, t = (int)Math.Floor(s.Y * PixelScale) - 1;
            int r = (int)Math.Ceiling((s.X + s.Width) * PixelScale) + 2, b = (int)Math.Ceiling((s.Y + s.Height) * PixelScale) + 2;
            var d = Math.Max(0, (int)Math.Floor(2 * s.Radius * PixelScale) - 2);
            var part = Win32.CreateRoundRectRgn(l, t, r, b, d, d);
            Win32.CombineRgn(total, total, part, 2);
            Win32.DeleteObject(part);
        }
        Win32.GetRgnBox(total, out _regionBox);
        if (Win32.SetWindowRgn(Hwnd, total, true) == 0) Win32.DeleteObject(total); // on success Windows owns it
    }

    /// <summary>Passive content must never take focus, so activation is only possible while the user has a panel open.</summary>
    public void SetActivatable(bool value)
    {
        _activatable = value;
        var ex = Win32.GetWindowLongPtr(Hwnd, Win32.GWL_EXSTYLE) | (nint)Win32.WS_EX_TOOLWINDOW;
        ex &= ~(nint)Win32.WS_EX_APPWINDOW;
        Win32.SetWindowLongPtr(Hwnd, Win32.GWL_EXSTYLE, value ? ex & ~(nint)Win32.WS_EX_NOACTIVATE : ex | (nint)Win32.WS_EX_NOACTIVATE);
    }

    public void Close() => _window.Close();

    private sealed partial class TransparentBackdrop : SystemBackdrop
    {
        [DllImport("CoreMessaging.dll")] private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);
        [StructLayout(LayoutKind.Sequential)] private struct DispatcherQueueOptions { public int Size, ThreadType, ApartmentType; }

        private static global::Windows.UI.Composition.Compositor? s_compositor;

        protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
        {
            base.OnTargetConnected(target, root);
            // The backdrop brush belongs to the system compositor, which needs a system dispatcher queue on this thread.
            if (global::Windows.System.DispatcherQueue.GetForCurrentThread() is null)
                Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(new() { Size = 12, ThreadType = 2, ApartmentType = 0 }, out _));
            s_compositor ??= new();
            target.SystemBackdrop = s_compositor.CreateColorBrush(global::Windows.UI.Color.FromArgb(0, 0, 0, 0));
        }

        /// <summary>The base class throws here when the theme or contrast changes, as it knows no configuration for a plain brush.</summary>
        protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot root) { }

        protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
        {
            base.OnTargetDisconnected(target);
            target.SystemBackdrop = null;
        }
    }
}
