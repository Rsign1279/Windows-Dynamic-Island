using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Island.E2E;

/// <summary>
/// Starts programs with the rights an app normally has. A CI runner is an administrator without UAC, people's apps are not:
/// they get a filtered token at medium integrity, and that decides for example whether drag and drop works.
/// </summary>
internal static unsafe partial class NormalUser
{
    private const uint Query = 0x8;
    [StructLayout(LayoutKind.Sequential)] private struct STARTUPINFO { public int Cb; public nint Reserved, Desktop, Title; public fixed int Rest[8]; public short Show, Cb2; public nint Reserved2, In, Out, Err; }
    [StructLayout(LayoutKind.Sequential)] private struct PROCESS_INFORMATION { public nint Process, Thread; public int Pid, Tid; }

    [LibraryImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenProcessToken(nint process, uint access, out nint token);
    [LibraryImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetTokenInformation(nint token, int kind, void* data, int size, out int needed);
    [LibraryImport("advapi32.dll")] private static partial uint* GetSidSubAuthority(nint sid, uint index);
    [LibraryImport("advapi32.dll")] private static partial byte* GetSidSubAuthorityCount(nint sid);
    [LibraryImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetTokenInformation(nint token, int kind, void* data, int size);
    [LibraryImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SaferCreateLevel(uint scope, uint level, uint flags, out nint handle, nint reserved);
    [LibraryImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SaferComputeTokenFromLevel(nint level, nint token, out nint result, uint flags, nint reserved);
    [LibraryImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SaferCloseLevel(nint level);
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

    /// <summary>What "runas /trustlevel:0x20000" uses, plus access for the user to what the process creates.</summary>
    private static nint FilteredToken()
    {
        if (!SaferCreateLevel(2, 0x20000, 1, out var level, 0)) throw new Win32Exception();
        try
        {
            if (!SaferComputeTokenFromLevel(level, 0, out var token, 0, 0)) throw new Win32Exception();
            using var me = WindowsIdentity.GetCurrent();
            byte[] user = Bytes(me.User!), medium = Bytes(new SecurityIdentifier("S-1-16-8192"));
            var dacl = new DiscretionaryAcl(false, false, 2);
            dacl.AddAccess(AccessControlType.Allow, me.User!, 0x10000000, 0, 0);
            dacl.AddAccess(AccessControlType.Allow, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), 0x10000000, 0, 0);
            var acl = new byte[dacl.BinaryLength]; dacl.GetBinaryForm(acl, 0);
            fixed (byte* u = user, m = medium, d = acl)
            {
                var label = stackalloc nint[2]; label[0] = (nint)m; label[1] = 0x20; // SE_GROUP_INTEGRITY
                nint owner = (nint)u, list = (nint)d;
                if (!SetTokenInformation(token, 4, &owner, sizeof(nint)) || !SetTokenInformation(token, 6, &list, sizeof(nint))
                    || !SetTokenInformation(token, 25, label, 2 * sizeof(nint) + medium.Length)) throw new Win32Exception();
            }
            return token;
        }
        finally { SaferCloseLevel(level); }
    }

    private static byte[] Bytes(SecurityIdentifier sid) { var b = new byte[sid.BinaryLength]; sid.GetBinaryForm(b, 0); return b; }

    public static Process Start(string exe, IReadOnlyDictionary<string, string> variables)
    {
        using var self = Process.GetCurrentProcess();
        if (Integrity(self) <= 0x2000)
        {
            var info = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var (k, v) in variables) info.Environment[k] = v;
            return Process.Start(info)!;
        }
        var all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables()) all[(string)e.Key] = (string)e.Value!;
        foreach (var (k, v) in variables) all[k] = v;
        var block = (string.Concat(all.Select(e => $"{e.Key}={e.Value}\0")) + "\0").ToCharArray();
        var token = FilteredToken();
        try
        {
            var startup = new STARTUPINFO { Cb = sizeof(STARTUPINFO) };
            if (!CreateProcessWithTokenW(token, 0, exe, $"\"{exe}\"\0".ToCharArray(), 0x400, block, Path.GetDirectoryName(exe)!, startup, out var started)) throw new Win32Exception();
            var process = Process.GetProcessById(started.Pid);
            _ = process.SafeHandle; // keeps the exit code readable
            CloseHandle(started.Thread); CloseHandle(started.Process);
            return process;
        }
        finally { CloseHandle(token); }
    }
}
