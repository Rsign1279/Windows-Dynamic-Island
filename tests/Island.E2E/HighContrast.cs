using System.Runtime.InteropServices;

namespace Island.E2E;

/// <summary>The Windows contrast theme switch.</summary>
internal static unsafe partial class HighContrast
{
    private struct Info { public uint Size, Flags; public nint Scheme; }
    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint parameter, Info* value, uint flags);

    public static bool Get()
    {
        var info = new Info { Size = (uint)sizeof(Info) };
        return SystemParametersInfo(0x42, info.Size, &info, 0) && (info.Flags & 1) != 0;
    }

    public static void Set(bool on)
    {
        var info = new Info { Size = (uint)sizeof(Info) };
        SystemParametersInfo(0x42, info.Size, &info, 0);
        info.Flags = on ? info.Flags | 1 : info.Flags & ~1u;
        SystemParametersInfo(0x43, info.Size, &info, 2 /* tell every program */);
    }
}
