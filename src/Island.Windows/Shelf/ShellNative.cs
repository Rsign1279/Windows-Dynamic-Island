using System.Runtime.InteropServices;

namespace Island.Windows.Shelf;

/// <summary>Shell COM and Win32 calls. Everything here needs an STA thread; see <see cref="StaWorker"/>.</summary>
internal static unsafe partial class ShellNative
{
    public const int ErrorFileNotFound = 2, ErrorPathNotFound = 3, ErrorAccessDenied = 5, ErrorNoAssociation = 1155, ErrorCancelled = 1223;

    private static readonly Guid EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039"); // BHID_EnumItems

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        object BindToHandler(nint context, in Guid handler, in Guid iid);
        IShellItem GetParent();
        nint GetDisplayName(uint form);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig]
        int Next(uint count, out IShellItem? item, out uint fetched);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(Size size, ImageFlags flags, out nint bitmap);
    }

    /// <summary>SIIGBF. The default is a thumbnail when there is one, otherwise the icon.</summary>
    [Flags]
    public enum ImageFlags { Default = 0, IconOnly = 4 }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size
    {
        public int Width, Height;
    }

    [DllImport("shell32", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string name, nint context, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out object? item);

    [LibraryImport("shell32", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string name, nint context, out nint idList, uint attributes, uint* attributesOut);

    [LibraryImport("shell32")]
    private static partial int SHOpenFolderAndSelectItems(nint folder, uint count, nint items, uint flags);

    [LibraryImport("shlwapi", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AssocIsDangerous(string extension);

    /// <summary>Name and relative parsing name of every child of a shell folder.</summary>
    public static List<(string Name, string ParsingName)> ListFolder(string parsingName)
    {
        const uint NormalDisplay = 0, ParentRelativeParsing = 0x80018001;
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(parsingName, 0, typeof(IShellItem).GUID, out var folder));
        var items = new List<(string, string)>();
        IEnumShellItems? children = null;
        try
        {
            children = (IEnumShellItems)((IShellItem)folder!).BindToHandler(0, EnumItems, typeof(IEnumShellItems).GUID);
            while (children.Next(1, out var item, out var fetched) == 0 && fetched == 1 && item is not null)
            {
                try
                {
                    items.Add((TakeString(item.GetDisplayName(NormalDisplay)), TakeString(item.GetDisplayName(ParentRelativeParsing))));
                }
                catch (COMException)
                {
                    // One broken entry must not hide the others.
                }
                finally
                {
                    Marshal.ReleaseComObject(item);
                }
            }
            return items;
        }
        finally
        {
            if (children is not null) Marshal.ReleaseComObject(children);
            Marshal.ReleaseComObject(folder!);
        }
    }

    private static string TakeString(nint memory)
    {
        try { return Marshal.PtrToStringUni(memory) ?? ""; }
        finally { Marshal.FreeCoTaskMem(memory); }
    }

    /// <summary>Thumbnail or icon as top-down premultiplied BGRA, or null.</summary>
    public static (byte[] Bgra, int Width, int Height)? GetImage(string parsingName, int size, ImageFlags flags)
    {
        if (SHCreateItemFromParsingName(parsingName, 0, typeof(IShellItemImageFactory).GUID, out var item) != 0 || item is null) return null;
        try
        {
            if (((IShellItemImageFactory)item).GetImage(new Size { Width = size, Height = size }, flags, out var bitmap) != 0) return null;
            try { return ReadBitmap(bitmap); }
            finally { DeleteObject(bitmap); }
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    /// <summary>Opens the parent folder in File Explorer with the item selected. Returns an HRESULT.</summary>
    public static int Reveal(string path)
    {
        var result = SHParseDisplayName(path, 0, out var idList, 0, null);
        if (result != 0) return result;
        try { return SHOpenFolderAndSelectItems(idList, 0, 0, 0); }
        finally { Marshal.FreeCoTaskMem(idList); }
    }

    // ShellExecuteEx

    [StructLayout(LayoutKind.Sequential)]
    private struct ExecuteInfo
    {
        public uint Size, Mask;
        public nint Window;
        public char* Verb, File, Parameters, Directory;
        public int Show;
        public nint Instance, IdList;
        public char* Class;
        public nint ClassKey;
        public uint HotKey;
        public nint IconOrMonitor, Process;
    }

    [LibraryImport("shell32", EntryPoint = "ShellExecuteExW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShellExecuteEx(ExecuteInfo* info);

    /// <summary>
    /// Runs the default verb. There is deliberately no way to pass arguments. Windows' own security prompts still appear.
    /// Returns 0 or a Win32 error code.
    /// </summary>
    public static int Execute(string file, string? directory = null, string? verb = null)
    {
        const uint NoAsync = 0x100, NoErrorUi = 0x400;
        const int ShowNormal = 1;
        fixed (char* f = file, d = directory, v = verb)
        {
            var info = new ExecuteInfo { Size = (uint)sizeof(ExecuteInfo), Mask = NoAsync | NoErrorUi, File = f, Directory = d, Verb = v, Show = ShowNormal };
            return ShellExecuteEx(&info) ? 0 : Marshal.GetLastPInvokeError() is var error and not 0 ? error : -1;
        }
    }

    // GDI

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type, Width, Height, WidthBytes;
        public ushort Planes, BitsPixel;
        public nint Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPels, YPels;
        public uint ClrUsed, ClrImportant, Color;
    }

    [LibraryImport("gdi32", EntryPoint = "GetObjectW")]
    private static partial int GetObject(nint handle, int size, Bitmap* bitmap);
    [LibraryImport("gdi32")]
    private static partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte* bits, BitmapInfo* info, uint usage);
    [LibraryImport("gdi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint handle);
    [LibraryImport("user32")]
    private static partial nint GetDC(nint window);
    [LibraryImport("user32")]
    private static partial int ReleaseDC(nint window, nint dc);

    private static (byte[], int, int)? ReadBitmap(nint handle)
    {
        Bitmap bitmap;
        if (GetObject(handle, sizeof(Bitmap), &bitmap) == 0 || bitmap.Width is <= 0 or > 4096 || bitmap.Height is <= 0 or > 4096) return null;
        // A negative height asks for top-down rows whatever the bitmap's own orientation is.
        var info = new BitmapInfo { Size = 40, Width = bitmap.Width, Height = -bitmap.Height, Planes = 1, BitCount = 32 };
        var pixels = new byte[bitmap.Width * bitmap.Height * 4];
        var dc = GetDC(0);
        try
        {
            fixed (byte* p = pixels)
                return GetDIBits(dc, handle, 0, (uint)bitmap.Height, p, &info, 0) == bitmap.Height ? (pixels, bitmap.Width, bitmap.Height) : null;
        }
        finally
        {
            ReleaseDC(0, dc);
        }
    }
}
