using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Island.E2E;

/// <summary>
/// What Windows itself records about a process. Private working set, CPU time and context switches come from
/// NtQuerySystemInformation, the source Task Manager uses.
/// </summary>
internal static unsafe partial class ProcessProbe
{
    public sealed record ThreadUse(uint Id, uint Switches);
    public sealed record Snapshot(long At, double CpuMs, long PrivateWorkingSet, long WorkingSet, long PrivateBytes, int Handles, ThreadUse[] Threads)
    {
        public double Seconds(Snapshot earlier) => Stopwatch.GetElapsedTime(earlier.At, At).TotalSeconds;
        /// <summary>CPU time since then, in percent of one logical processor.</summary>
        public double CpuPercent(Snapshot earlier) => (CpuMs - earlier.CpuMs) / 10 / Seconds(earlier);
        public double SwitchesPerSecond(Snapshot earlier) => Busiest(earlier).Sum(t => (double)t.Switches) / Seconds(earlier);
        public IEnumerable<ThreadUse> Busiest(Snapshot earlier)
        {
            var before = earlier.Threads.ToDictionary(t => t.Id, t => t.Switches);
            return Threads.Select(t => t with { Switches = t.Switches - before.GetValueOrDefault(t.Id) }).OrderByDescending(t => t.Switches);
        }
    }

    [LibraryImport("ntdll.dll")] private static partial int NtQuerySystemInformation(int kind, void* data, int size, out int needed);
    [LibraryImport("ntdll.dll")] private static partial int NtSetSystemInformation(int kind, void* data, int size);
    [LibraryImport("ntdll.dll")] private static partial int RtlAdjustPrivilege(uint privilege, [MarshalAs(UnmanagedType.U1)] bool enable, [MarshalAs(UnmanagedType.U1)] bool thread, out byte before);
    [LibraryImport("user32.dll")] private static partial uint GetGuiResources(nint process, uint kind);
    [LibraryImport("kernel32.dll")] private static partial nint OpenThread(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);
    [LibraryImport("kernel32.dll")] private static partial int GetThreadDescription(nint thread, out char* text);
    [LibraryImport("kernel32.dll")] private static partial nint LocalFree(void* memory);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint handle);
    [LibraryImport("kernel32.dll")] private static partial nuint VirtualQueryEx(nint process, nint address, out Region region, nuint size);
    [LibraryImport("kernel32.dll", EntryPoint = "K32QueryWorkingSetEx")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool QueryWorkingSetEx(nint process, Page* pages, int size);
    [LibraryImport("kernel32.dll", EntryPoint = "K32GetMappedFileNameW")] private static partial int GetMappedFileName(nint process, nint address, char* name, int size);

    [StructLayout(LayoutKind.Sequential)] private struct Region { public nint Base, AllocationBase; public uint AllocationProtect; public ushort Partition; public nint Size; public uint State, Protect, Type; }
    [StructLayout(LayoutKind.Sequential)] private struct Page { public nint Address; public ulong Attributes; }

    /// <summary>Reads SYSTEM_PROCESS_INFORMATION of 64-bit Windows: 256 bytes, then 80 for each thread.</summary>
    public static Snapshot Read(string image, int? pid = null)
    {
        var size = 1 << 21;
        while (true)
        {
            var data = (byte*)NativeMemory.Alloc((nuint)size);
            try
            {
                var status = NtQuerySystemInformation(5, data, size, out var needed);
                if (status == unchecked((int)0xC0000004)) { size = needed + (1 << 18); continue; }
                if (status < 0) throw new Failure($"NtQuerySystemInformation: 0x{status:X8}");
                for (var p = data; ; p += *(uint*)p)
                {
                    var name = new string(*(char**)(p + 64), 0, *(ushort*)(p + 56) / 2);
                    if (name.Equals(image, StringComparison.OrdinalIgnoreCase) && (pid is null || *(long*)(p + 80) == pid))
                    {
                        var threads = new ThreadUse[*(uint*)(p + 4)];
                        for (var i = 0; i < threads.Length; i++) threads[i] = new((uint)*(long*)(p + 256 + i * 80 + 48), *(uint*)(p + 256 + i * 80 + 64));
                        return new(Stopwatch.GetTimestamp(), (*(long*)(p + 40) + *(long*)(p + 48)) / 10_000.0, *(long*)(p + 8), *(long*)(p + 144), *(long*)(p + 200), *(int*)(p + 96), threads);
                    }
                    if (*(uint*)p == 0) throw new Failure($"{image} is not running");
                }
            }
            finally { NativeMemory.Free(data); }
        }
    }

    public static uint GdiObjects(Process p) => GetGuiResources(p.Handle, 0);
    public static uint UserObjects(Process p) => GetGuiResources(p.Handle, 1);

    public static string NameOf(ThreadUse thread)
    {
        var handle = OpenThread(0x800, false, thread.Id);
        if (handle == 0) return "";
        try
        {
            if (GetThreadDescription(handle, out var text) < 0) return "";
            var name = new string(text);
            LocalFree(text);
            return name;
        }
        finally { CloseHandle(handle); }
    }

    /// <summary>
    /// Empties the file cache, so that the next start reads from disk what no running program has loaded, as the first start
    /// after signing in does. Needs administrator rights.
    /// </summary>
    public static bool DropFileCache()
    {
        if (RtlAdjustPrivilege(13, true, false, out _) < 0) return false; // SeProfileSingleProcessPrivilege
        var ok = true;
        foreach (var command in (int[])[3, 4]) ok &= NtSetSystemInformation(80, &command, 4) >= 0; // flush modified pages, purge standby
        return ok;
    }

    /// <summary>Which files and allocations the resident pages belong to.</summary>
    public static (string Text, double DotnetHeapMb, double SharedMb) WorkingSetMap(Process process)
    {
        var groups = new Dictionary<string, (long Private, long Shared, long Reserved)>();
        var handle = process.Handle;
        var pages = new Page[4096];
        var name = stackalloc char[520];
        for (nint at = 0; VirtualQueryEx(handle, at, out var r, (nuint)sizeof(Region)) != 0; at = r.Base + r.Size)
        {
            if (r.State == 0x10000) continue; // free
            string key;
            if (r.Type == 0x20000) key = $"private {r.AllocationBase:x}";
            else
            {
                var length = GetMappedFileName(handle, r.Base, name, 520);
                key = (r.Type == 0x1000000 ? "image " : "mapped ") + (length > 0 ? Path.GetFileName(new string(name, 0, length)) : "(no file)");
            }
            var (own, shared, reserved) = groups.GetValueOrDefault(key);
            reserved += r.Size;
            if (r.State == 0x1000)
                for (nint offset = 0; offset < r.Size;)
                {
                    var count = (int)Math.Min(pages.Length, (r.Size - offset) / 4096);
                    for (var i = 0; i < count; i++) pages[i] = new() { Address = r.Base + offset + i * 4096 };
                    fixed (Page* p = pages) QueryWorkingSetEx(handle, p, count * sizeof(Page));
                    for (var i = 0; i < count; i++)
                    {
                        if ((pages[i].Attributes & 1) == 0) continue;
                        if ((pages[i].Attributes & 0x8000) == 0) own += 4096; else shared += 4096;
                    }
                    offset += count * 4096;
                }
            groups[key] = (own, shared, reserved);
        }
        var text = new StringBuilder();
        foreach (var kind in (string[])["image", "mapped", "private"])
        {
            var of = groups.Where(g => g.Key.StartsWith(kind)).ToList();
            text.AppendLine($"total {kind,-8} private {Mb(of.Sum(g => g.Value.Private))} MB, shared {Mb(of.Sum(g => g.Value.Shared))} MB");
        }
        // The runtime reserves twice the PC's memory in one piece for its heap; nothing else is nearly as large.
        var heap = groups.Where(g => g.Key.StartsWith("private") && g.Value.Reserved > 8L << 30).Sum(g => g.Value.Private);
        text.AppendLine($"of which the .NET heap {Mb(heap)} MB");
        text.AppendLine("private  shared  address space (MB)");
        foreach (var (key, v) in groups.OrderByDescending(g => g.Value.Private + g.Value.Shared).Take(70))
            text.AppendLine($"{Mb(v.Private),7} {Mb(v.Shared),7} {Mb(v.Reserved),9}  {key}");
        return (text.ToString(), heap / 1048576.0, groups.Values.Sum(g => g.Shared) / 1048576.0);
        static string Mb(long bytes) => (bytes / 1048576.0).ToString("0.0");
    }
}
