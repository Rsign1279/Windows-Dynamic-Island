using System.Runtime.InteropServices;
using Island.Core.Agents;
using Island.Core.Platform;

namespace Island.Windows.Agents;

public static partial class AgentIntegrations
{
    /// <summary>The manager for the current user, with the island-hook.exe next to this program.</summary>
    public static IAgentIntegrationManager Create(ILog log) => new AgentIntegrationManager(new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Path.Combine(AppContext.BaseDirectory, "island-hook.exe"),
        IsWindows: true, Environment.GetEnvironmentVariable, ShortPath), log);

    /// <summary>Null when the file does not exist. A drive without short names gives the path unchanged.</summary>
    internal static string? ShortPath(string path)
    {
        var buffer = new char[32768];
        var length = GetShortPathName(path, buffer, (uint)buffer.Length);
        return length == 0 || length >= buffer.Length ? null : new string(buffer, 0, (int)length);
    }

    [LibraryImport("kernel32", EntryPoint = "GetShortPathNameW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetShortPathName(string path, [Out] char[] buffer, uint size);
}
