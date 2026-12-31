using System.Runtime.InteropServices;
using Island.Core.Agents;
using Island.Core.Platform;

namespace Island.Windows.Agents;

/// <summary>The integrations of the current user, with the island-hook.exe next to this program.</summary>
public sealed partial class IntegrationInstaller(ILog log) : IAgentIntegrationManager
{
    private readonly AgentIntegrationManager _manager = new(new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Path.Combine(AppContext.BaseDirectory, "island-hook.exe"),
        IsWindows: true, Environment.GetEnvironmentVariable, ShortPath), log);

    public Task<IReadOnlyList<AgentIntegration>> ListAsync(CancellationToken ct = default) => _manager.ListAsync(ct);
    public Task<IntegrationResult> InstallAsync(string id, CancellationToken ct = default) => _manager.InstallAsync(id, ct);
    public Task<IntegrationResult> UninstallAsync(string id, CancellationToken ct = default) => _manager.UninstallAsync(id, ct);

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
