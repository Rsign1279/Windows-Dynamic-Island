using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Island.Hook;

// Also compiled into Island.Windows.

/// <summary>The parents of a process, from one snapshot.</summary>
internal static partial class ProcessTree
{
    private const int MaxDepth = 16;
    private static readonly HashSet<string> Shells = new(StringComparer.OrdinalIgnoreCase)
        { "cmd", "powershell", "pwsh", "bash", "sh", "dash", "zsh", "env", "conhost", "OpenConsole" };

    public readonly record struct Node(int Pid, string Name);

    /// <summary>
    /// The agent that started this hook: the nearest parent that is not a shell. Shells only live as long as the hook.
    /// </summary>
    public static (int Pid, DateTimeOffset? Started)? FindAgent()
    {
        foreach (var node in Ancestors(Environment.ProcessId).Skip(1))
            if (!Shells.Contains(node.Name))
                return (node.Pid, StartTime(node.Pid));
        return null;
    }

    public static DateTimeOffset? StartTime(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.StartTime;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
    }

    /// <summary>
    /// The process itself, then its parents. Windows does not clear a parent id when the parent exits and may reuse it,
    /// so the chain ends at a parent that is younger than its child.
    /// </summary>
    public static IEnumerable<Node> Ancestors(int pid)
    {
        var parentOf = OperatingSystem.IsWindows() ? WindowsSnapshot() : null;
        DateTimeOffset? childStart = null;
        for (var depth = 0; depth < MaxDepth && pid > 1; depth++)
        {
            (int Parent, string Name) entry;
            if (parentOf is not null)
            {
                if (!parentOf.TryGetValue(pid, out entry)) yield break;
            }
            else if (ReadProc(pid) is { } proc) entry = proc;
            else yield break;

            var start = StartTime(pid);
            if (start > childStart) yield break;
            childStart = start ?? childStart;
            yield return new Node(pid, entry.Name);
            pid = entry.Parent;
        }
    }

    private static (int Parent, string Name)? ReadProc(int pid)
    {
        try
        {
            // "pid (name) state ppid ..."; the name may itself contain parentheses.
            var stat = File.ReadAllText($"/proc/{pid}/stat");
            int open = stat.IndexOf('('), close = stat.LastIndexOf(')');
            return (int.Parse(stat[(close + 2)..].Split(' ')[1]), stat[(open + 1)..close]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { return null; }
    }

    private static unsafe Dictionary<int, (int Parent, string Name)> WindowsSnapshot()
    {
        var result = new Dictionary<int, (int, string)>();
        var snapshot = CreateToolhelp32Snapshot(2 /* TH32CS_SNAPPROCESS */, 0);
        if (snapshot == -1) return result;
        try
        {
            var entry = new ProcessEntry { Size = (uint)sizeof(ProcessEntry) };
            for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
                result[(int)entry.Pid] = ((int)entry.ParentPid, Path.GetFileNameWithoutExtension(new string(entry.ExeFile)));
        }
        finally { CloseHandle(snapshot); }
        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ProcessEntry
    {
        public uint Size, Usage, Pid;
        public nuint DefaultHeap;
        public uint Module, Threads, ParentPid;
        public int BasePriority;
        public uint Flags;
        public fixed char ExeFile[260];
    }

    [LibraryImport("kernel32")] private static partial nint CreateToolhelp32Snapshot(uint flags, uint pid);
    [LibraryImport("kernel32", EntryPoint = "Process32FirstW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32First(nint snapshot, ref ProcessEntry entry);
    [LibraryImport("kernel32", EntryPoint = "Process32NextW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32Next(nint snapshot, ref ProcessEntry entry);
    [LibraryImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
