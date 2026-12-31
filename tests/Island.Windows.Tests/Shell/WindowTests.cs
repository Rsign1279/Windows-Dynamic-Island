using System.Diagnostics;
using System.Runtime.InteropServices;
using Island.Windows.Clipboard;
using Island.Windows.Shell;

namespace Island.Windows.Tests.Shell;

public partial class WindowTests
{
    [LibraryImport("user32")] private static partial uint GetGuiResources(nint process, uint kind);

    [Fact]
    public void A_monitor_that_is_gone_falls_back_to_the_primary()
    {
        var primary = Assert.Single(Monitors.All(), m => m.IsPrimary);
        Assert.True(primary.Scale >= 1 && primary.Bounds.Width > 0 && primary.WorkArea.Height > 0);
        Assert.Equal(primary, Monitors.Resolve(@"\\?\DISPLAY#GONE#0"));
        Assert.Equal(primary, Monitors.Resolve(null));
        Assert.Equal(primary, Monitors.Resolve(primary.Id));
    }

    [Fact]
    public void Only_a_visible_window_without_a_caption_that_covers_the_monitor_is_fullscreen()
    {
        var monitor = Monitors.Resolve(null)!;
        var b = monitor.Bounds;
        const uint noActivate = 0x08000000, toolWindow = 0x80, popup = 0x80000000;
        var window = ClipboardNative.CreateWindowEx(noActivate | toolWindow, "Static", null, popup, b.Left, b.Top, b.Width, b.Height, 0, 0, 0, 0);
        Assert.NotEqual(0, window);
        try
        {
            Assert.False(FullscreenWatcher.IsFullscreen(window, monitor.Handle)); // not shown yet
            Win32.ShowWindow(window, 4);
            Assert.True(FullscreenWatcher.IsFullscreen(window, monitor.Handle));
            Assert.False(FullscreenWatcher.IsFullscreen(window, monitor.Handle + 1)); // another monitor
            Win32.SetWindowPos(window, 0, b.Left, b.Top, b.Width, b.Height - 1, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
            Assert.False(FullscreenWatcher.IsFullscreen(window, monitor.Handle));
        }
        finally { ClipboardNative.DestroyWindow(window); }
        Assert.False(FullscreenWatcher.IsFullscreen(window, monitor.Handle));
    }

    [Fact]
    public void Showing_the_shadow_again_and_again_does_not_leak()
    {
        using var process = Process.GetCurrentProcess();
        using var shadow = new ShadowWindow();
        void Show(int times)
        {
            for (var i = 0; i < times; i++)
            {
                shadow.Show(new(100, 0, 100 + 40 + i % 7, 60), 12, 1, 0);
                shadow.Hide();
            }
        }
        Show(10);
        var region = Win32.CreateRectRgn(0, 0, 1, 1); // so that 0 always means that counting failed
        var before = GetGuiResources(process.Handle, 0);
        Assert.NotEqual(0u, before);
        Show(1000);
        // Other tests of this process draw at the same time, so a few objects more or less mean nothing.
        Assert.InRange(GetGuiResources(process.Handle, 0), 0u, before + 200);
        Win32.DeleteObject(region);
    }
}
