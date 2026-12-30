using System.Runtime.InteropServices;
using Island.Core.Media;
using Island.Windows.Media.Interop;

namespace Island.Windows.Media;

/// <summary>One audio session of an app. <see cref="Volume"/> is free-threaded.</summary>
internal sealed record AppAudio(uint ProcessId, bool IsActive, ISimpleAudioVolume Volume);

/// <summary>Finds the Core Audio sessions that belong to the app behind a media session.</summary>
internal static partial class AppAudioSessions
{
    /// <summary>Sessions that are playing now come first. Empty when the app cannot be matched with certainty.</summary>
    public static IReadOnlyList<AppAudio> Find(string appId)
    {
        var found = new List<AppAudio>();
        var processes = new Lazy<Dictionary<uint, (uint Parent, string Exe)>>(ListProcesses);
        var enumerator = CoreAudio.CreateEnumerator();
        try
        {
            Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(CoreAudio.Render, 1 /* DEVICE_STATE_ACTIVE */, out var pointer));
            var devices = ComRef.Take<IMMDeviceCollection>(pointer);
            try
            {
                Marshal.ThrowExceptionForHR(devices.GetCount(out var count));
                for (uint i = 0; i < count; i++)
                {
                    if (devices.Item(i, out var device) < 0) continue;
                    // A device that disappears during the walk must not hide the others.
                    try { AddSessions(device, appId, processes, found); }
                    catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException) { }
                }
            }
            finally { ComRef.Release(devices); }
        }
        finally { ComRef.Release(enumerator); }
        return [.. found.OrderByDescending(s => s.IsActive)];
    }

    private static void AddSessions(nint device, string appId, Lazy<Dictionary<uint, (uint, string)>> processes, List<AppAudio> found)
    {
        var manager = CoreAudio.Activate<IAudioSessionManager2>(device);
        try
        {
            Marshal.ThrowExceptionForHR(manager.GetSessionEnumerator(out var pointer));
            var sessions = ComRef.Take<IAudioSessionEnumerator>(pointer);
            try
            {
                Marshal.ThrowExceptionForHR(sessions.GetCount(out var count));
                for (var i = 0; i < count; i++)
                {
                    if (sessions.GetSession(i, out var session) < 0) continue;
                    var control = ComRef.Take<IAudioSessionControl2>(session);
                    var keep = false;
                    try
                    {
                        const int expired = 2, active = 1;
                        if (control.GetState(out var state) < 0 || state == expired) continue;
                        if (control.GetProcessId(out var pid) < 0 || pid == 0 || !BelongsTo(pid, appId, processes.Value)) continue;
                        found.Add(new(pid, state == active, (ISimpleAudioVolume)control));
                        keep = true;
                    }
                    finally { if (!keep) ComRef.Release(control); }
                }
            }
            finally { ComRef.Release(sessions); }
        }
        finally { ComRef.Release(manager); }
    }

    private static bool BelongsTo(uint pid, string appId, Dictionary<uint, (uint Parent, string Exe)> processes)
    {
        // Apps that embed WebView2 play sound from a runtime process several levels below their own.
        for (var depth = 0; depth < 5 && processes.TryGetValue(pid, out var process); depth++, pid = process.Parent)
        {
            if (PackagedAppId(pid) is { } packaged)
            {
                if (string.Equals(packaged, appId, StringComparison.OrdinalIgnoreCase)) return true;
            }
            else if (AppIdentity.MatchesExecutable(appId, process.Exe)) return true;
            if (!process.Exe.Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return false;
    }

    private static unsafe string? PackagedAppId(uint pid)
    {
        const uint queryLimitedInformation = 0x1000;
        var handle = OpenProcess(queryLimitedInformation, 0, pid);
        if (handle == 0) return null;
        try
        {
            var buffer = stackalloc char[256];
            uint length = 256;
            return GetApplicationUserModelId(handle, ref length, buffer) == 0 ? new string(buffer) : null;
        }
        finally { CloseHandle(handle); }
    }

    private static unsafe Dictionary<uint, (uint, string)> ListProcesses()
    {
        var result = new Dictionary<uint, (uint, string)>();
        var snapshot = CreateToolhelp32Snapshot(2 /* TH32CS_SNAPPROCESS */, 0);
        if (snapshot == -1) return result;
        try
        {
            var entry = new ProcessEntry { Size = (uint)sizeof(ProcessEntry) };
            for (var more = Process32FirstW(snapshot, ref entry); more != 0; more = Process32NextW(snapshot, ref entry))
                result[entry.ProcessId] = (entry.ParentProcessId, new string(entry.ExeFile));
        }
        finally { CloseHandle(snapshot); }
        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ProcessEntry // PROCESSENTRY32W
    {
        public uint Size, Usage, ProcessId;
        public nuint DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int BasePriority;
        public uint Flags;
        public fixed char ExeFile[260];
    }

    [LibraryImport("kernel32")] private static partial nint OpenProcess(uint access, int inherit, uint processId);
    [LibraryImport("kernel32")] private static partial int CloseHandle(nint handle);
    [LibraryImport("kernel32")] private static unsafe partial int GetApplicationUserModelId(nint process, ref uint length, char* id);
    [LibraryImport("kernel32")] private static partial nint CreateToolhelp32Snapshot(uint flags, uint processId);
    [LibraryImport("kernel32")] private static partial int Process32FirstW(nint snapshot, ref ProcessEntry entry);
    [LibraryImport("kernel32")] private static partial int Process32NextW(nint snapshot, ref ProcessEntry entry);
}
