using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Island.Core.Clipboard;
using Island.Core.Platform;
using Windows.Graphics.Imaging;
using static Island.Windows.Clipboard.ClipboardNative;

namespace Island.Windows.Clipboard;

/// <summary>
/// Reads and writes the Windows clipboard on its own thread. Reading can block for as long as the source app takes to
/// render its data (up to 30 seconds when it hangs), so it must not happen on the UI thread. The thread sleeps in
/// GetMessage until Windows posts WM_CLIPBOARDUPDATE to a message-only window; nothing is polled.
/// </summary>
public sealed class ClipboardMonitor : IClipboardMonitor, IDisposable
{
    private const uint RunQueued = WM_APP;
    private const nuint CaptureTimer = 1;
    /// <summary>Apps such as Office replace the clipboard several times per copy; only the final state is read.</summary>
    private const uint SettleMs = 80, BusyRetryMs = 500;
    private const int MaxBusyRetries = 5, MaxFiles = 1000;
    private const long MaxDibBytes = 260L * 1024 * 1024;

    // https://learn.microsoft.com/windows/win32/dataxchg/clipboard-formats#cloud-clipboard-and-clipboard-history-formats
    internal static readonly uint ExcludeFromMonitors = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    internal static readonly uint CanIncludeInHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    /// <summary>An older convention that password managers such as KeePass still set.</summary>
    internal static readonly uint ViewerIgnore = RegisterClipboardFormat("Clipboard Viewer Ignore");
    // CanUploadToCloudClipboard is ignored on purpose: it only restricts syncing to other devices, which Island never does.
    internal static readonly uint PngFormat = RegisterClipboardFormat("PNG");
    private static readonly uint PreferredDropEffect = RegisterClipboardFormat("Preferred DropEffect");

    private readonly ILog _log;
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly string _className = "Island.Clipboard." + Guid.NewGuid().ToString("N");
    private readonly WindowProcedure _procedure; // kept alive for the window class
    private readonly Thread _thread;
    private nint _window;
    private bool _listening, _capturePending;
    private int _busyRetries;

    public Func<string?, bool>? Accept { get; set; }
    public event Action<ClipContent>? Captured;

    public ClipboardMonitor(ILog log)
    {
        _log = log;
        _procedure = OnMessage;
        var ready = new TaskCompletionSource();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Island clipboard" };
        _thread.Start();
        ready.Task.GetAwaiter().GetResult();
    }

    public void Start() => Post(() =>
    {
        if (_listening) return;
        _listening = AddClipboardFormatListener(_window);
        if (!_listening) _log.Error("clipboard", $"Cannot listen for changes, error {Marshal.GetLastPInvokeError()}");
    });

    public void Stop() => Post(() =>
    {
        _listening = false;
        RemoveClipboardFormatListener(_window);
    });

    public async Task<bool> WriteAsync(ClipItem item)
    {
        List<(uint, byte[])> formats;
        switch (item.Kind)
        {
            case ClipKind.Image:
                if (item.ImagePng is not { } png) return false;
                try
                {
                    // Most programs paste CF_DIB; the PNG keeps transparency for those that support it.
                    var (pixels, width, height) = await ImageCodec.DecodeAsync(png, BitmapAlphaMode.Premultiplied).ConfigureAwait(false);
                    formats = [(PngFormat, png), (CF_DIB, Dib.FromPremultipliedBgra(pixels, width, height))];
                }
                catch (Exception ex)
                {
                    _log.Error("clipboard", "Could not decode a stored image", ex);
                    return false;
                }
                break;
            case ClipKind.Files:
                formats = [(CF_HDROP, DropFiles.Build((item.Text ?? "").Split('\n'))), (PreferredDropEffect, [1, 0, 0, 0])]; // copy, never move
                break;
            default:
                formats = [(CF_UNICODETEXT, Encoding.Unicode.GetBytes(item.Text + '\0'))];
                break;
        }
        return await WriteFormatsAsync(formats).ConfigureAwait(false);
    }

    internal Task<bool> WriteFormatsAsync(IReadOnlyList<(uint Format, byte[] Data)> formats)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Post(() => result.SetResult(Write(formats)))) result.SetResult(false);
        return result.Task;
    }

    private unsafe bool Write(IReadOnlyList<(uint Format, byte[] Data)> formats)
    {
        if (!OpenWithRetry()) return false;
        try
        {
            if (!EmptyClipboard()) return false;
            foreach (var (format, data) in formats)
            {
                const uint Moveable = 2;
                var memory = GlobalAlloc(Moveable, (nuint)data.Length);
                if (memory == 0) return false;
                data.CopyTo(new Span<byte>(GlobalLock(memory), data.Length));
                GlobalUnlock(memory);
                if (SetClipboardData(format, memory) != 0) continue; // Windows owns the memory now
                GlobalFree(memory);
                return false;
            }
            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    private unsafe void Run(TaskCompletionSource ready)
    {
        var instance = GetModuleHandle(0);
        fixed (char* name = _className)
        {
            var definition = new WindowClass
            {
                Size = (uint)sizeof(WindowClass), Instance = instance, ClassName = name,
                Procedure = Marshal.GetFunctionPointerForDelegate(_procedure),
            };
            if (RegisterClassEx(&definition) != 0) _window = CreateWindowEx(0, _className, null, 0, 0, 0, 0, 0, HWND_MESSAGE, 0, instance, 0);
        }
        if (_window == 0)
        {
            ready.SetException(new Win32Exception());
            return;
        }
        ready.SetResult();
        Message message;
        while (GetMessage(&message, 0, 0, 0) > 0) DispatchMessage(&message);
        UnregisterClass(_className, instance);
    }

    private bool Post(Action action)
    {
        _queue.Enqueue(action);
        return PostMessage(_window, RunQueued, 0, 0);
    }

    private nint OnMessage(nint window, uint message, nint wParam, nint lParam)
    {
        try
        {
            switch (message)
            {
                case RunQueued:
                    while (_queue.TryDequeue(out var action)) action();
                    return 0;
                case WM_CLIPBOARDUPDATE:
                    _busyRetries = 0;
                    ScheduleCapture(SettleMs);
                    return 0;
                case WM_TIMER:
                    KillTimer(window, CaptureTimer);
                    _capturePending = false;
                    if (_listening) Capture();
                    return 0;
                case WM_DESTROY:
                    PostQuitMessage(0);
                    return 0;
            }
        }
        catch (Exception ex)
        {
            // An exception must not unwind through native frames; one lost item is the worst outcome here.
            _log.Error("clipboard", "Could not process a clipboard change", ex);
            return 0;
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    private void ScheduleCapture(uint delay)
    {
        // Not restarted while pending, so a program that writes continuously cannot postpone it forever.
        if (_capturePending) return;
        _capturePending = SetTimer(_window, CaptureTimer, delay, 0) != 0;
    }

    private void Capture()
    {
        if (!OpenWithRetry())
        {
            if (_busyRetries++ < MaxBusyRetries) ScheduleCapture(BusyRetryMs);
            else _log.Info("clipboard", "Gave up on a change because another program holds the clipboard");
            return;
        }

        string? app;
        string? text = null;
        string[]? files = null;
        byte[]? png = null, dib = null;
        try
        {
            // Everything is checked while the clipboard is open, so the content cannot change after the check.
            var owner = GetClipboardOwner();
            if (owner == _window) return; // our own write
            app = ExecutableName(owner);
            // Some programs clear their ownership. The foreground app is then the best guess for the exclusion list only.
            if (Accept?.Invoke(app ?? ExecutableName(GetForegroundWindow())) != true || IsExcluded()) return;

            if (IsClipboardFormatAvailable(CF_HDROP)) files = ReadFiles();
            else if (IsClipboardFormatAvailable(CF_UNICODETEXT)) text = ReadText();
            if (files is null && string.IsNullOrWhiteSpace(text))
            {
                png = Read(PngFormat, ClipContent.MaxImageBytes);
                if (png is null) dib = Read(CF_DIB, MaxDibBytes);
            }
        }
        finally
        {
            CloseClipboard();
        }

        // Slow work happens after closing, so other programs are not locked out.
        if (files is { Length: > 0 }) Captured?.Invoke(ClipContent.FromFiles(files, app));
        else if (!string.IsNullOrWhiteSpace(text)) Captured?.Invoke(ClipContent.FromText(text, app));
        else if (ToPng(png, dib) is { } image) Captured?.Invoke(ClipContent.FromImage(image, app));
    }

    /// <summary>Honors the opt-outs of the source app. A marker that is present but unreadable counts as an opt-out.</summary>
    private static bool IsExcluded()
    {
        if (IsClipboardFormatAvailable(ExcludeFromMonitors) || IsClipboardFormatAvailable(ViewerIgnore)) return true;
        return IsClipboardFormatAvailable(CanIncludeInHistory)
            && (Read(CanIncludeInHistory, 64) is not { Length: >= 4 } value || BitConverter.ToUInt32(value) == 0);
    }

    private bool OpenWithRetry()
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (OpenClipboard(_window)) return true;
            Thread.Sleep(10 + attempt * 10); // blocks only this thread; about half a second in total
        }
        return false;
    }

    /// <summary>A copy of the data, or null when it is absent or larger than <paramref name="max"/>.</summary>
    private static unsafe byte[]? Read(uint format, long max)
    {
        if (!IsClipboardFormatAvailable(format)) return null;
        var memory = GetClipboardData(format);
        if (memory == 0) return null;
        var size = (long)GlobalSize(memory);
        if (size == 0 || size > max) return null;
        var data = GlobalLock(memory);
        if (data == null) return null;
        try
        {
            return new ReadOnlySpan<byte>(data, (int)size).ToArray();
        }
        finally
        {
            GlobalUnlock(memory);
        }
    }

    private static string? ReadText()
    {
        // The block may be a little larger than the text in it.
        if (Read(CF_UNICODETEXT, (ClipContent.MaxTextLength + 1024L) * 2) is not { } bytes) return null;
        var chars = MemoryMarshal.Cast<byte, char>(bytes);
        var end = chars.IndexOf('\0');
        if (end >= 0) chars = chars[..end];
        return chars.Length <= ClipContent.MaxTextLength ? chars.ToString() : null;
    }

    /// <summary>Null when the list is too long to keep; a shortened list would be misleading when pasted.</summary>
    private static unsafe string[]? ReadFiles()
    {
        var drop = GetClipboardData(CF_HDROP);
        if (drop == 0) return null;
        var count = DragQueryFileW(drop, uint.MaxValue, null, 0);
        if (count is 0 or > MaxFiles) return null;
        var files = new string[count];
        for (uint i = 0; i < count; i++)
        {
            var length = DragQueryFileW(drop, i, null, 0);
            var buffer = new char[length + 1];
            fixed (char* p = buffer) DragQueryFileW(drop, i, p, length + 1);
            files[i] = new string(buffer, 0, (int)length);
        }
        return files;
    }

    private byte[]? ToPng(byte[]? png, byte[]? dib)
    {
        if (png is not null)
        {
            if (!Png.TryMeasure(png, out _, out _, out var length)) return null;
            return length == png.Length ? png : png[..length];
        }
        if (dib is null || Dib.ToBmp(dib) is not { } bmp) return null;
        try
        {
            var encoded = ImageCodec.ToPngAsync(bmp).GetAwaiter().GetResult();
            return encoded.Length <= ClipContent.MaxImageBytes ? encoded : null;
        }
        catch (Exception ex)
        {
            _log.Error("clipboard", "Could not convert an image", ex);
            return null;
        }
    }

    public void Dispose()
    {
        if (Post(() => DestroyWindow(_window))) _thread.Join(TimeSpan.FromSeconds(2));
    }
}
