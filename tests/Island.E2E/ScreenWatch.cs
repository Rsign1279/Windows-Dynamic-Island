using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Island.E2E;

/// <summary>
/// Every update of one part of the desktop, with the time Windows presented it, through DXGI desktop duplication. It
/// sees what the compositor put on the screen, whichever process drew it, and reads no pixels.
/// </summary>
internal sealed unsafe partial class ScreenWatch : IDisposable
{
    /// <param name="Dirty">Bounds of what changed inside the watched area.</param>
    /// <param name="Updates">Desktop updates merged into this one; more than 1 when this watcher was too slow.</param>
    public readonly record struct Frame(long At, Desktop.RECT Dirty, uint Updates);

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameInfo
    {
        public long LastPresent, LastMouse;
        public uint Updates;
        public int Coalesced, Masked, PointerX, PointerY, PointerVisible;
        public uint MetadataSize, PointerShapeSize;
    }

    [LibraryImport("dxgi.dll")] private static partial int CreateDXGIFactory1(in Guid iid, out void* factory);
    [LibraryImport("d3d11.dll")] private static partial int D3D11CreateDevice(void* adapter, int type, nint software, uint flags, void* levels, uint count, uint sdk, out void* device, out int level, void** context);

    private readonly Desktop.RECT _area;
    private readonly void* _device, _output;
    private void* _duplication;
    private readonly Thread _thread;
    private readonly List<Frame> _frames = [];
    private volatile bool _stop;

    private static void*** V(void* o) => (void***)o;
    private static int Query(void* o, Guid iid, out void* result) { fixed (void** p = &result) return ((delegate* unmanaged<void*, Guid*, void**, int>)(*V(o))[0])(o, &iid, p); }
    private static void Release(void* o) { if (o is not null) ((delegate* unmanaged<void*, uint>)(*V(o))[2])(o); }
    private static int Child(void* o, int slot, uint index, out void* result) { fixed (void** p = &result) return ((delegate* unmanaged<void*, uint, void**, int>)(*V(o))[slot])(o, index, p); }

    public ScreenWatch(Desktop.RECT area)
    {
        _area = area;
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(new("770aae78-f26f-4dba-a829-253c83d1b387"), out var factory));
        var error = unchecked((int)0x887A0002);
        for (uint a = 0; _duplication is null && Child(factory, 12, a, out var adapter) >= 0; a++) // IDXGIFactory1::EnumAdapters1
        {
            if (Child(adapter, 7, 0, out var output) >= 0) // IDXGIAdapter::EnumOutputs
            {
                if ((error = D3D11CreateDevice(adapter, 0, 0, 0, null, 0, 7, out _device, out _, null)) >= 0
                    && (error = Query(output, new("00cddea8-939b-4b83-a340-a685226666cc"), out _output)) >= 0) error = Duplicate();
                Release(output);
            }
            Release(adapter);
        }
        Release(factory);
        if (_duplication is null) throw new Failure($"the desktop cannot be watched: 0x{error:X8}");
        _thread = new(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private int Duplicate() { fixed (void** p = &_duplication) return ((delegate* unmanaged<void*, void*, void**, int>)(*V(_output))[22])(_output, _device, p); }

    private void Loop()
    {
        var rects = stackalloc Desktop.RECT[256];
        while (!_stop)
        {
            if (_duplication is null && Duplicate() < 0) { Thread.Sleep(50); continue; }
            FrameInfo info; void* resource = null;
            var result = ((delegate* unmanaged<void*, uint, FrameInfo*, void**, int>)(*V(_duplication))[8])(_duplication, 100, &info, &resource);
            if (result == unchecked((int)0x887A0027)) continue; // timeout: nothing changed
            if (result < 0) { Release(_duplication); _duplication = null; continue; }
            if (info.LastPresent != 0)
            {
                uint size = 0;
                var ok = ((delegate* unmanaged<void*, uint, void*, uint*, int>)(*V(_duplication))[9])(_duplication, (uint)(256 * sizeof(Desktop.RECT)), rects, &size) >= 0;
                var dirty = ok ? default : _area;
                for (var i = 0; ok && i < size / sizeof(Desktop.RECT); i++)
                {
                    var r = rects[i];
                    r = new() { L = Math.Max(r.L, _area.L), T = Math.Max(r.T, _area.T), R = Math.Min(r.R, _area.R), B = Math.Min(r.B, _area.B) };
                    if (r.W <= 0 || r.H <= 0) continue;
                    dirty = dirty.W == 0 ? r : new() { L = Math.Min(r.L, dirty.L), T = Math.Min(r.T, dirty.T), R = Math.Max(r.R, dirty.R), B = Math.Max(r.B, dirty.B) };
                }
                if (dirty.W > 0) lock (_frames) _frames.Add(new(info.LastPresent, dirty, info.Updates));
            }
            Release(resource);
            ((delegate* unmanaged<void*, int>)(*V(_duplication))[14])(_duplication);
        }
    }

    public List<Frame> Since(long timestamp) { lock (_frames) return [.. _frames.Where(f => f.At > timestamp)]; }

    /// <summary>Waits until nothing has changed for a while.</summary>
    public void WaitForRest(double quietMs = 300, double maxSeconds = 4)
    {
        var start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start).TotalSeconds < maxSeconds)
        {
            long last;
            lock (_frames) last = _frames.Count == 0 ? start : Math.Max(start, _frames[^1].At);
            if (Stopwatch.GetElapsedTime(last).TotalMilliseconds > quietMs) return;
            Thread.Sleep(20);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(1000);
        Release(_duplication); Release(_output); Release(_device);
    }
}
