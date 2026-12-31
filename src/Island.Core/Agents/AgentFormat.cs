using System.Globalization;

namespace Island.Core.Agents;

/// <summary>Wording shared by the agent views. Kept here so that it can be tested without a UI.</summary>
public static class AgentFormat
{
    public static string Name(AgentProvider provider) => provider switch
    {
        AgentProvider.ClaudeCode => "Claude Code",
        AgentProvider.Codex => "Codex",
        AgentProvider.Cursor => "Cursor",
        AgentProvider.GeminiCli => "Gemini CLI",
        AgentProvider.Copilot => "GitHub Copilot",
        AgentProvider.OpenCode => "OpenCode",
        _ => "Agent",
    };

    public static string State(AgentState state) => state switch
    {
        AgentState.Idle => "Ready",
        AgentState.Initializing => "Starting",
        AgentState.Thinking => "Thinking",
        AgentState.Executing => "Working",
        AgentState.RunningTools => "Using a tool",
        AgentState.EditingFiles => "Editing files",
        AgentState.RunningTests => "Running tests",
        AgentState.WaitingForInput => "Waiting for you",
        AgentState.ApprovalRequired => "Needs approval",
        AgentState.Blocked => "Blocked",
        AgentState.Completed => "Finished",
        AgentState.Failed => "Failed",
        AgentState.Disconnected => "Disconnected",
        _ => "No status yet",
    };

    /// <summary>A turn is in progress, so its running time means something.</summary>
    public static bool IsActive(AgentState state) => state is AgentState.Initializing or AgentState.Thinking or AgentState.Executing
        or AgentState.RunningTools or AgentState.EditingFiles or AgentState.RunningTests or AgentState.WaitingForInput or AgentState.ApprovalRequired;

    public static bool NeedsUser(AgentState state) => state is AgentState.WaitingForInput or AgentState.ApprovalRequired;

    /// <summary>What the agent does now, or why it stopped.</summary>
    public static string Status(AgentSession s) => s.State switch
    {
        AgentState.Blocked or AgentState.Failed when s.Error is { } error => $"{State(s.State)}: {error}",
        AgentState.RunningTests when s.Activity is { } activity => $"Running tests: {activity}",
        AgentState.RunningTools or AgentState.EditingFiles or AgentState.Executing when s.Activity is { } activity => activity,
        _ => State(s.State),
    };

    /// <summary>Running time of a turn, or the time since the last news.</summary>
    public static string Time(AgentSession s, DateTimeOffset now) =>
        IsActive(s.State) ? Duration(now - s.StartedAt) : now - s.LastUpdate < TimeSpan.FromMinutes(1) ? "just now" : $"{Duration(now - s.LastUpdate)} ago";

    public static string Duration(TimeSpan t) => t.TotalSeconds < 0 ? "0s"
        : t.TotalMinutes < 1 ? $"{(int)t.TotalSeconds}s"
        : t.TotalHours < 1 ? $"{(int)t.TotalMinutes}m"
        : t.TotalDays < 1 ? $"{(int)t.TotalHours}h {t.Minutes}m"
        : $"{(int)t.TotalDays}d {t.Hours}h";

    /// <summary>Context size and cost as far as the agent reported them, otherwise null.</summary>
    public static string? Usage(AgentSession s, CultureInfo? culture = null)
    {
        List<string> parts = [];
        if (s.InputTokens is { } input) parts.Add($"{Count(input, culture)} tokens in");
        if (s.OutputTokens is { } output) parts.Add($"{Count(output, culture)} out");
        if (s.CostUsd is { } cost) parts.Add(cost is > 0 and < 0.01m ? "<$0.01" : "$" + cost.ToString("0.00", culture));
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private static string Count(long n, CultureInfo? culture) => n switch
    {
        < 1000 => n.ToString(culture),
        < 999_500 => (n / 1000d).ToString(n < 99_950 ? "0.#" : "0", culture) + "K",
        _ => (n / 1_000_000d).ToString("0.#", culture) + "M",
    };

    /// <summary>The line in the compact island: what needs the user comes first.</summary>
    public static string Summary(IReadOnlyList<AgentSession> sessions, int pendingApprovals)
    {
        if (pendingApprovals > 0) return pendingApprovals == 1 ? "1 approval waiting" : $"{pendingApprovals} approvals waiting";
        var active = sessions.Where(s => IsActive(s.State)).ToList();
        var waiting = active.Count(s => NeedsUser(s.State));
        if (waiting > 0) return waiting == 1 ? "1 agent waiting for you" : $"{waiting} agents waiting for you";
        return active.Count switch { 0 => "No agents working", 1 => Status(active[0]), var n => $"{n} agents working" };
    }

    /// <summary>One sentence for the approval card.</summary>
    public static string Sentence(ApprovalRequest r) => r.Summary.Length == 0 ? $"Asks to use {r.ToolName}." : $"Asks to use {r.ToolName}: {r.Summary}";
}
