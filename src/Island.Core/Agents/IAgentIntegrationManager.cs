namespace Island.Core.Agents;

public enum IntegrationStatus
{
    /// <summary>The agent itself was not found on this PC.</summary>
    ToolNotFound,
    NotInstalled,
    Installed,
    /// <summary>Hooks from another Island version or location are present; installing again repairs them.</summary>
    Outdated,
    /// <summary>The agent's configuration could not be read safely. Island will not touch it.</summary>
    Error,
}

/// <param name="Id">Stable key, e.g. "claude".</param>
/// <param name="Description">Plain text for the settings row: what it does and what it cannot do.</param>
/// <param name="ConfigPath">The file that installing changes, shown to the user before they confirm.</param>
/// <param name="Problem">Why the status is <see cref="IntegrationStatus.Error"/>.</param>
public sealed record AgentIntegration(
    string Id,
    AgentProvider Provider,
    string Name,
    IntegrationStatus Status,
    string Description,
    string ConfigPath,
    string? Problem = null);

/// <summary>On failure <see cref="Message"/> says why, and the agent's configuration is unchanged.</summary>
public sealed record IntegrationResult(bool Success, string Message, string? BackupPath = null);

/// <summary>Adds and removes Island's hooks in the configuration of coding agents.</summary>
public interface IAgentIntegrationManager
{
    /// <summary>Reads the current state from disk. Does not change anything.</summary>
    Task<IReadOnlyList<AgentIntegration>> ListAsync(CancellationToken ct = default);
    /// <summary>Only call this in direct response to a user click. Safe to repeat.</summary>
    Task<IntegrationResult> InstallAsync(string id, CancellationToken ct = default);
    /// <summary>Only call this in direct response to a user click. Removes only what Island added.</summary>
    Task<IntegrationResult> UninstallAsync(string id, CancellationToken ct = default);
}
