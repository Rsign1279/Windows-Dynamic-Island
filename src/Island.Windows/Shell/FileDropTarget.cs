using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Island.Windows.Shell;

[GeneratedComInterface, Guid("00000122-0000-0000-C000-000000000046")]
internal partial interface IOleDropTarget
{
    [PreserveSig] int DragEnter(nint data, uint keys, FileDropTarget.Point at, ref uint effect);
    [PreserveSig] int DragOver(uint keys, FileDropTarget.Point at, ref uint effect);
    [PreserveSig] int DragLeave();
    [PreserveSig] int Drop(nint data, uint keys, FileDropTarget.Point at, ref uint effect);
}

/// <summary>Draws the picture that travels with the pointer; without it the picture vanishes over the island.</summary>
[GeneratedComInterface, Guid("4657278B-411B-11D2-839A-00C04FD918D0")]
internal partial interface IDropTargetHelper
{
    [PreserveSig] int DragEnter(nint window, nint data, in FileDropTarget.Point at, uint effect);
    [PreserveSig] int DragLeave();
    [PreserveSig] int DragOver(in FileDropTarget.Point at, uint effect);
    [PreserveSig] int Drop(nint data, in FileDropTarget.Point at, uint effect);
}

/// <summary>
/// Accepts files dragged onto a window, as references. XAML's own drop support never registers itself for a window like
/// the overlay. Create, use and dispose on the window's thread; the callbacks arrive there as well.
/// </summary>
[GeneratedComClass]
public sealed unsafe partial class FileDropTarget : IOleDropTarget, IDisposable
{
    public struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)] private struct FormatEtc { public ushort Format; public nint Device; public uint Aspect; public int Index; public uint Medium; }
    [StructLayout(LayoutKind.Sequential)] private struct StgMedium { public uint Medium; public nint Handle, Release; }

    private const uint None = 0, Copy = 1, Link = 4;
    private const int AlreadyRegistered = unchecked((int)0x80040101);
    private static readonly StrategyBasedComWrappers s_wrappers = new();
    private readonly nint _window, _self;
    private readonly IDropTargetHelper? _helper;
    private readonly Action<Exception> _failed;
    private bool _accepting;

    /// <param name="failed">An exception must not reach the program that the files come from.</param>
    public FileDropTarget(nint window, Action<Exception> failed)
    {
        (_window, _failed) = (window, failed);
        Marshal.ThrowExceptionForHR(OleInitialize(0));
        Guid clsid = new("4657278A-411B-11D2-839A-00C04FD918D0"), helper = typeof(IDropTargetHelper).GUID, target = typeof(IOleDropTarget).GUID;
        if (CoCreateInstance(clsid, 0, 1, helper, out var h) >= 0)
        {
            _helper = (IDropTargetHelper)s_wrappers.GetOrCreateObjectForComInstance(h, CreateObjectFlags.None);
            Marshal.Release(h);
        }
        var unknown = s_wrappers.GetOrCreateComInterfaceForObject(this, CreateComInterfaceFlags.None);
        var hr = Marshal.QueryInterface(unknown, target, out _self);
        Marshal.Release(unknown);
        Marshal.ThrowExceptionForHR(hr);
        hr = RegisterDragDrop(window, _self);
        if (hr == AlreadyRegistered && RevokeDragDrop(window) >= 0) hr = RegisterDragDrop(window, _self);
        Marshal.ThrowExceptionForHR(hr);
    }

    /// <summary>Files are over the window. Return false to refuse them.</summary>
    public Func<int, bool>? Entered { get; set; }
    public Action? Left { get; set; }
    public Action<IReadOnlyList<string>>? Dropped { get; set; }

    int IOleDropTarget.DragEnter(nint data, uint keys, Point at, ref uint effect)
    {
        var allowed = effect;
        effect = None;
        try
        {
            var count = Files(data, namesToo: false).Count;
            _accepting = count > 0 && Entered?.Invoke(count) == true;
            effect = Effect(allowed);
            _helper?.DragEnter(_window, data, at, effect);
        }
        catch (Exception e) { _failed(e); }
        return 0;
    }

    int IOleDropTarget.DragOver(uint keys, Point at, ref uint effect)
    {
        effect = Effect(effect);
        _helper?.DragOver(at, effect);
        return 0;
    }

    int IOleDropTarget.DragLeave()
    {
        try
        {
            _helper?.DragLeave();
            if (_accepting) Left?.Invoke();
            _accepting = false;
        }
        catch (Exception e) { _failed(e); }
        return 0;
    }

    int IOleDropTarget.Drop(nint data, uint keys, Point at, ref uint effect)
    {
        var allowed = effect;
        effect = None;
        try
        {
            effect = Effect(allowed);
            _helper?.Drop(data, at, effect);
            if (_accepting) Dropped?.Invoke(Files(data, namesToo: true));
            _accepting = false;
        }
        catch (Exception e)
        {
            effect = None;
            _failed(e);
        }
        return 0;
    }

    /// <summary>
    /// Link where possible, because only a reference is kept. Never move: the source would then delete its file.
    /// </summary>
    private uint Effect(uint allowed) => !_accepting ? None : (allowed & Link) != 0 ? Link : allowed & Copy;

    /// <summary>
    /// The paths in the dragged data. Empty when there are none, as with attachments that only exist inside another program.
    /// </summary>
    private static List<string> Files(nint data, bool namesToo)
    {
        var paths = new List<string>();
        var format = new FormatEtc { Format = 15 /* CF_HDROP */, Aspect = 1, Index = -1, Medium = 1 /* TYMED_HGLOBAL */ };
        StgMedium medium;
        // IDataObject::GetData is the first method after the three of IUnknown.
        var getData = (delegate* unmanaged[Stdcall]<nint, FormatEtc*, StgMedium*, int>)(*(void***)data)[3];
        if (getData(data, &format, &medium) != 0) return paths;
        try
        {
            var count = DragQueryFile(medium.Handle, uint.MaxValue, null, 0);
            for (uint i = 0; i < count; i++)
            {
                if (!namesToo) { paths.Add(""); continue; }
                var buffer = new char[DragQueryFile(medium.Handle, i, null, 0) + 1];
                fixed (char* b = buffer) paths.Add(new(b, 0, (int)DragQueryFile(medium.Handle, i, b, (uint)buffer.Length)));
            }
        }
        finally { ReleaseStgMedium(&medium); }
        return paths;
    }

    public void Dispose()
    {
        _ = RevokeDragDrop(_window);
        Marshal.Release(_self);
        OleUninitialize();
    }

    [LibraryImport("ole32")] private static partial int OleInitialize(nint reserved);
    [LibraryImport("ole32")] private static partial void OleUninitialize();
    [LibraryImport("ole32")] private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);
    [LibraryImport("ole32")] private static partial int RegisterDragDrop(nint window, nint target);
    [LibraryImport("ole32")] private static partial int RevokeDragDrop(nint window);
    [LibraryImport("ole32")] private static partial void ReleaseStgMedium(StgMedium* medium);
    [LibraryImport("shell32", EntryPoint = "DragQueryFileW")] private static partial uint DragQueryFile(nint drop, uint index, char* name, uint size);
}
