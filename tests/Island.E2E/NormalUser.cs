using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Island.E2E;

/// <summary>
/// Starts programs with the rights File Explorer has. A CI runner is elevated, people's apps are not, and Windows refuses
/// drag and drop from a normal program to an elevated one.
/// </summary>
internal static unsafe partial class NormalUser
{
    private const uint Query = 0x8, AllForLaunch = 0x1 | 0x2 | 0x8 | 0x80 | 0x100; // assign, duplicate, query, adjust default, adjust session
    [StructLayout(LayoutKind.Sequential)] private struct STARTUPINFO { public int Cb; public nint Reserved, Desktop, Title; public fixed int Rest[8]; public short Show, Cb2; public nint Reserved2, In, Out, Err; }
    [StructLayout(LayoutKind.Sequential)] private struct PROCESS_INFORMATION { public nint Process, Thread; public int Pid, Tid; }

    [LibraryImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenProcessToken(nint process, uint access, out nint token);
    [LibraryImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetTokenInformation(nint token, int kind, void* data, int size, out int needed);
    [LibraryImport("advapi32.dll")] private static partial uint* GetSidSubAuthority(nint sid, uint index);
    [LibraryImport("advapi32.dll")] private static partial byte* GetSidSubAuthorityCount(nint sid);
    [LibraryImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DuplicateTokenEx(nint token, uint access, nint attributes, int level, int type, out nint copy);
    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessWithTokenW(nint token, uint logon, string app, [In, Out] char[] commandLine, uint flags, char[] environment, string directory, in STARTUPINFO startup, out PROCESS_INFORMATION process);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint h);

    /// <summary>0x2000 is a normal program, 0x3000 an elevated one.</summary>
    public static uint Integrity(Process p)
    {
        if (!OpenProcessToken(p.Handle, Query, out var token)) throw new Win32Exception();
        try
        {
            var buffer = stackalloc byte[128];
            if (!GetTokenInformation(token, 25, buffer, 128, out _)) throw new Win32Exception();
            var sid = *(nint*)buffer;
            return *GetSidSubAuthority(sid, (uint)*GetSidSubAuthorityCount(sid) - 1);
        }
        finally { CloseHandle(token); }
    }

    public static Process Start(string exe, IReadOnlyDictionary<string, string> variables)
    {
        using var self = Process.GetCurrentProcess();
        using var explorer = Process.GetProcessesByName("explorer").FirstOrDefault(p => p.SessionId == self.SessionId);
        if (explorer is null || Integrity(self) <= Integrity(explorer))
        {
            var info = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var (k, v) in variables) info.Environment[k] = v;
            return Process.Start(info)!;
        }
        var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables()) all[(string)e.Key] = (string)e.Value!;
        foreach (var (k, v) in variables) all[k] = v;
        var block = (string.Concat(all.Select(e => $"{e.Key}={e.Value}\0")) + "\0").ToCharArray();
        if (!OpenProcessToken(explorer.Handle, 0x2, out var token)) throw new Win32Exception();
        try
        {
            if (!DuplicateTokenEx(token, AllForLaunch, 0, 2, 1, out var copy)) throw new Win32Exception();
            try
            {
                var startup = new STARTUPINFO { Cb = sizeof(STARTUPINFO) };
                if (!CreateProcessWithTokenW(copy, 0, exe, $"\"{exe}\"\0".ToCharArray(), 0x400, block, Path.GetDirectoryName(exe)!, startup, out var started)) throw new Win32Exception();
                var process = Process.GetProcessById(started.Pid);
                _ = process.SafeHandle; // keeps the exit code readable
                CloseHandle(started.Thread); CloseHandle(started.Process);
                return process;
            }
            finally { CloseHandle(copy); }
        }
        finally { CloseHandle(token); }
    }
}
