using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Island.Core.Media;
using Island.Windows.Media.Interop;

namespace Island.Windows.Media;

/// <summary>The name Windows shows for an app id in the Start menu, for packaged and desktop apps alike.</summary>
internal static partial class ShellNames
{
    public static string? ForApp(string appId)
    {
        if (!AppIdentity.IsSafeForShell(appId)) return null;
        if (SHCreateItemFromParsingName($@"shell:AppsFolder\{appId}", 0, typeof(IShellItem).GUID, out var pointer) < 0) return null;
        var item = ComRef.Take<IShellItem>(pointer);
        try
        {
            if (item.GetDisplayName(0 /* SIGDN_NORMALDISPLAY */, out var text) < 0) return null;
            try { return Marshal.PtrToStringUni(text); }
            finally { Marshal.FreeCoTaskMem(text); }
        }
        finally { ComRef.Release(item); }
    }

    [LibraryImport("shell32", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint context, in Guid iid, out nint item);
}

[GeneratedComInterface, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
internal partial interface IShellItem
{
    [PreserveSig] int BindToHandler(nint context, in Guid handler, in Guid iid, out nint result);
    [PreserveSig] int GetParent(out nint parent);
    [PreserveSig] int GetDisplayName(uint form, out nint name);
}
