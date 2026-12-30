namespace Island.Core.Agents;

/// <summary>Normalized lifecycle. Adapters only report states a real integration event establishes.</summary>
public enum AgentState
{
    Unknown, Idle, Initializing, Thinking, Executing, RunningTools, EditingFiles, RunningTests,
    WaitingForInput, ApprovalRequired, Blocked, Completed, Failed, Disconnected,
}

public enum AgentProvider { Unknown, ClaudeCode, Codex, Cursor, GeminiCli, Copilot, OpenCode }

/// <summary>A normalized event from any provider. Null means the provider did not report it.</summary>
public sealed record AgentEvent
{
    public required AgentProvider Provider { get; init; }
    public required string SessionId { get; init; }
    public required AgentState State { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public string? WorkingDirectory { get; init; }
    public string? Task { get; init; }
    public string? Activity { get; init; }
    public string? ToolName { get; init; }
    public string? Error { get; init; }
    public long? InputTokens { get; init; }
    public long? OutputTokens { get; init; }
    public decimal? CostUsd { get; init; }
    public bool SessionEnded { get; init; }
    /// <summary>Process id of the agent's host (terminal or IDE), used to focus its window.</summary>
    public int? HostProcessId { get; init; }
}

/// <summary>A session as shown in the UI, built by folding events.</summary>
public sealed record AgentSession
{
    public required AgentProvider Provider { get; init; }
    public required string SessionId { get; init; }
    public required AgentState State { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public required DateTimeOffset LastUpdate { get; init; }
    public string? WorkingDirectory { get; init; }
    public string? Task { get; init; }
    public string? Activity { get; init; }
    public string? ToolName { get; init; }
    public string? Error { get; init; }
    public long? InputTokens { get; init; }
    public long? OutputTokens { get; init; }
    public decimal? CostUsd { get; init; }
    public int? HostProcessId { get; init; }
    /// <summary>Last path segment of the working directory; the grouping key in the UI.</summary>
    public string ProjectName =>
        WorkingDirectory?.TrimEnd('/', '\\').Split('/', '\\').LastOrDefault() is { Length: > 0 } n ? n : "Unknown project";
}

public enum ApprovalDecision
{
    /// <summary>Island takes no position and the agent shows its own prompt.</summary>
    Defer,
    Allow,
    Deny,
}

/// <summary>A pending permission request. It resolves to Defer on timeout, disconnect or shutdown, never to Allow.</summary>
public sealed record ApprovalRequest(
    string Id,
    AgentProvider Provider,
    string SessionId,
    string ToolName,
    string Summary,
    string? FullDetail,
    string? WorkingDirectory,
    DateTimeOffset RequestedAt,
    DateTimeOffset ExpiresAt,
    bool SupportsDirectDecision,
    bool IsSecuritySensitive);

public interface IAgentService
{
    IReadOnlyList<AgentSession> Sessions { get; }
    IReadOnlyList<ApprovalRequest> PendingApprovals { get; }
    /// <summary>Raised on any thread.</summary>
    event Action? Changed;
    event Action<AgentSession>? SessionTransitioned;
    event Action<ApprovalRequest>? ApprovalRequested;
    /// <summary>Only call this in direct response to a user click.</summary>
    bool Resolve(string approvalId, ApprovalDecision decision);
}
