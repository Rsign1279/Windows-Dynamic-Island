using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Island.Core.Ipc;

namespace Island.Core.Agents;

/// <summary>Which open prompts of a session an event shows to be answered.</summary>
/// <remarks>
/// The end or start of a turn settles the whole session: a denial inside a subagent leaves no event of its own, and a
/// card withdrawn too early only means that the user answers in the agent.
/// </remarks>
internal enum Settles { Nothing, SameTool, Session }

/// <param name="CanDecide">The agent accepts an allow or deny from a hook, and Island can show everything it would allow.</param>
internal sealed record PermissionPrompt(string ToolName, string Summary, string? Detail, bool CanDecide, bool IsSensitive);

/// <param name="AgentKey">The subagent the event comes from, or empty for the main one.</param>
/// <param name="ToolKey">See <see cref="ToolCalls.Key"/>. Null when the tool call cannot be identified.</param>
internal sealed record ParsedHook(AgentEvent Event, string AgentKey, string? ToolKey, Settles Settles, PermissionPrompt? Prompt);

/// <summary>
/// Turns hook payloads into <see cref="AgentEvent"/>. Pure. Unknown events, or known ones that say nothing about the
/// session's state, have <see cref="AgentState.Unknown"/>, which leaves the state as it is.
/// Contracts: docs/integrations/agents.md.
/// </summary>
internal static class HookAdapter
{
    /// <summary>More than this cannot be reviewed in a small panel; the agent's own prompt has to do.</summary>
    public const int MaxReviewableChars = 64 * 1024;

    public static AgentProvider? Provider(string id) => id switch
    {
        "claude" => AgentProvider.ClaudeCode,
        "codex" => AgentProvider.Codex,
        "gemini" => AgentProvider.GeminiCli,
        _ => null,
    };

    /// <summary>Null when the payload does not identify a session.</summary>
    public static ParsedHook? Parse(HookMessage message)
    {
        if (Provider(message.Provider) is not { } provider) return null;
        var p = message.Payload;
        if (Text(p, "session_id") is not { Length: <= 128 } session) return null;
        var parsed = provider == AgentProvider.GeminiCli ? Gemini(p) : ClaudeStyle(p, message.Truncated);
        return parsed with
        {
            Event = parsed.Event with
            {
                Provider = provider, SessionId = session, Timestamp = message.Timestamp, HostProcessId = message.AgentPid,
                WorkingDirectory = Text(p, "cwd") is { Length: <= 1024 } cwd ? AgentText.Visible(cwd) : null,
            },
        };
    }

    /// <summary>Claude Code, and Codex, which adopted the same event names and fields.</summary>
    private static ParsedHook ClaudeStyle(JsonElement p, bool truncated)
    {
        var agent = Text(p, "agent_id") ?? "";
        var tool = Text(p, "tool_name") is { Length: <= 256 } t ? t : null;
        var input = Object(p, "tool_input");
        ParsedHook Event(AgentState state, string? activity = null, Settles settles = Settles.Nothing) =>
            // What a subagent does is not the state of the session, which is still running the subagent.
            new(new() { Provider = default, SessionId = "", Timestamp = default, State = agent == "" ? state : AgentState.Unknown, Activity = activity },
                agent, tool is null ? null : ToolCalls.Key(tool, input), settles, null);

        switch (Text(p, "hook_event_name"))
        {
            // Compaction restarts the session's context in the middle of its work.
            case "SessionStart": return Event(Text(p, "source") == "compact" ? AgentState.Unknown : AgentState.Idle);
            case "UserPromptSubmit": return WithTask(Event(AgentState.Thinking, settles: Settles.Session), Text(p, "prompt"));
            case "PreToolUse" when tool is "AskUserQuestion": return Event(AgentState.WaitingForInput, "Asked you a question");
            case "PreToolUse" when tool is "ExitPlanMode": return Event(AgentState.WaitingForInput, "Has a plan for you to review");
            case "PreToolUse" when tool is not null: return WithTool(Event(ToolCalls.Classify(tool, input), ToolCalls.Activity(tool, input)), tool);
            case "PostToolUse" or "PostToolUseFailure" or "PermissionDenied": return Event(AgentState.Thinking, settles: Settles.SameTool);

            case "PermissionRequest" when tool is "AskUserQuestion": return Event(AgentState.WaitingForInput, "Asked you a question");
            case "PermissionRequest" when tool is "ExitPlanMode": return Event(AgentState.WaitingForInput, "Has a plan for you to review");
            case "PermissionRequest" when tool is not null:
                var detail = truncated ? null : Detail(input);
                var parsed = Event(AgentState.ApprovalRequired, ToolCalls.Activity(tool, input));
                return parsed with
                {
                    Event = parsed.Event with { State = AgentState.ApprovalRequired, ToolName = Name(tool) },
                    Prompt = new(Name(tool), Summary(tool, input), detail,
                        CanDecide: detail is { Length: > 0 and <= MaxReviewableChars },
                        IsSensitive: detail is not null && ToolCalls.IsSensitive(tool, input, RawText(input))),
                };

            case "Notification":
                var message = AgentText.Line(Text(p, "message"));
                return Text(p, "notification_type") switch
                {
                    "permission_prompt" => Event(AgentState.ApprovalRequired, message),
                    "elicitation_dialog" or "elicitation_url_dialog" => Event(AgentState.WaitingForInput, message),
                    "elicitation_response" or "elicitation_complete" or "quota_auto_resume_fired" => Event(AgentState.Thinking),
                    "quota_auto_resume_stale" or "quota_auto_resume_disabled" => Event(AgentState.Blocked, message),
                    "idle_prompt" => Event(AgentState.Idle),
                    _ => Event(AgentState.Unknown),
                };
            case "Elicitation": return Event(AgentState.WaitingForInput, AgentText.Line(Text(p, "message")) ?? "A tool asks for input");
            case "ElicitationResult": return Event(AgentState.Thinking);
            case "PreCompact": return Event(AgentState.Thinking, "Compacting the conversation");
            case "PostCompact" when Text(p, "trigger") == "manual": return Event(AgentState.Idle);

            case "Stop": return HasBackgroundWork(p)
                ? Event(AgentState.Executing, "Waiting for background work", Settles.Session)
                : Event(AgentState.Completed, settles: Settles.Session);
            case "StopFailure":
                var (state, error) = Failure(Text(p, "error"));
                var failed = Event(state, settles: Settles.Session);
                return failed with { Event = failed.Event with { Error = error } };
            case "Interrupt": return Event(AgentState.Idle, "Interrupted", Settles.Session);
            case "SessionEnd":
                var ended = Event(AgentState.Idle, settles: Settles.Session);
                return ended with { Event = ended.Event with { SessionEnded = true } };
            default: return Event(AgentState.Unknown);
        }
    }

    private static ParsedHook Gemini(JsonElement p)
    {
        var tool = Text(p, "tool_name") is { Length: <= 256 } t ? t : null;
        var input = Object(p, "tool_input");
        ParsedHook Event(AgentState state, string? activity = null, Settles settles = Settles.Nothing, string? key = null) =>
            new(new() { Provider = default, SessionId = "", Timestamp = default, State = state, Activity = activity }, "", key, settles, null);

        switch (Text(p, "hook_event_name"))
        {
            case "SessionStart": return Event(AgentState.Idle);
            case "BeforeAgent": return WithTask(Event(AgentState.Thinking, settles: Settles.Session), Text(p, "prompt"));
            case "BeforeTool" when tool is "ask_user": return Event(AgentState.WaitingForInput, "Asked you a question");
            case "BeforeTool" when tool is "exit_plan_mode": return Event(AgentState.WaitingForInput, "Has a plan for you to review");
            case "BeforeTool" when tool is not null: return WithTool(Event(ToolCalls.Classify(tool, input), ToolCalls.Activity(tool, input)), tool);
            case "AfterTool" when tool is not null:
                return Event(AgentState.Thinking, settles: Settles.SameTool, key: ToolCalls.Key(tool, input));
            case "Notification" when Text(p, "notification_type") == "ToolPermission":
                var details = Object(p, "details");
                var type = ToolCalls.Text(details, "type");
                if (type is "ask_user" or "exit_plan_mode") return Event(AgentState.WaitingForInput);
                var command = ToolCalls.Text(details, "command");
                var name = type switch
                {
                    "exec" => "Shell",
                    "edit" => "Edit",
                    "mcp" when ToolCalls.Text(details, "toolName") is { } mcp => AgentText.Line(mcp, 60)!,
                    _ => "Tool",
                };
                var summary = AgentText.Line(command ?? ToolCalls.Text(details, "filePath") ?? ToolCalls.Text(details, "title"))
                    ?? AgentText.Line(Text(p, "message")) ?? "Asks for permission";
                // Only a shell command can be recognized again when the tool has run.
                var key = type == "exec" && command is not null ? ToolCalls.Key("run_shell_command", details) : null;
                var parsed = Event(AgentState.ApprovalRequired, summary, key: key);
                return parsed with
                {
                    Event = parsed.Event with { ToolName = name },
                    Prompt = new(name, summary, Detail(details), CanDecide: false,
                        IsSensitive: command is not null && ToolCalls.IsSensitive("run_shell_command", details, command)),
                };
            case "PreCompress": return Event(AgentState.Thinking, "Compacting the conversation");
            case "AfterAgent": return Event(AgentState.Completed, settles: Settles.Session);
            case "SessionEnd":
                var ended = Event(AgentState.Idle, settles: Settles.Session);
                return ended with { Event = ended.Event with { SessionEnded = true } };
            default: return Event(AgentState.Unknown);
        }
    }

    /// <summary>Session cost and context size from a Claude Code status line payload.</summary>
    public static (string SessionId, long? InputTokens, long? OutputTokens, decimal? CostUsd)? ParseStatusLine(JsonElement p)
    {
        if (Text(p, "session_id") is not { } session) return null;
        var window = Object(p, "context_window");
        return (session, Count(window, "total_input_tokens"), Count(window, "total_output_tokens"),
            Object(p, "cost") is { } cost && cost.TryGetProperty("total_cost_usd", out var usd)
                && usd.ValueKind == JsonValueKind.Number && usd.TryGetDecimal(out var value) && value >= 0 ? value : null);

        static long? Count(JsonElement? e, string name) =>
            e is { } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n >= 0 ? n : null;
    }

    private static (AgentState, string) Failure(string? error) => error switch
    {
        "rate_limit" => (AgentState.Blocked, "Usage limit reached"),
        "authentication_failed" or "oauth_org_not_allowed" or "cloud_credential_error" => (AgentState.Blocked, "Sign-in problem"),
        "billing_error" or "account_on_hold" => (AgentState.Blocked, "Billing problem"),
        "server_error" => (AgentState.Failed, "The model service had an error"),
        "max_output_tokens" => (AgentState.Failed, "The answer was too long"),
        "invalid_request" => (AgentState.Failed, "The request was rejected"),
        "model_not_found" => (AgentState.Failed, "The model is not available"),
        _ => (AgentState.Failed, "The turn ended with an error"),
    };

    /// <summary>True for work that wakes the agent when it ends. A dev server left running does not count.</summary>
    private static bool HasBackgroundWork(JsonElement p) =>
        p.TryGetProperty("background_tasks", out var tasks) && tasks.ValueKind == JsonValueKind.Array
        && tasks.EnumerateArray().Any(t => t.ValueKind == JsonValueKind.Object && Text(t, "type") is "subagent" or "workflow" or "teammate");

    /// <summary>
    /// The first line the user wrote. Editors and Claude Code itself add blocks in angle brackets, which are not the task.
    /// </summary>
    private static ParsedHook WithTask(ParsedHook parsed, string? prompt)
    {
        var line = prompt?.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && l[0] != '<');
        return parsed with { Event = parsed.Event with { Task = AgentText.Line(line, 200) } };
    }

    private static ParsedHook WithTool(ParsedHook parsed, string tool) =>
        parsed.Event.State == AgentState.Unknown ? parsed : parsed with { Event = parsed.Event with { ToolName = Name(tool) } };

    private static string Name(string tool) => AgentText.Line(ToolCalls.DisplayName(tool), 60) ?? "Tool";

    private static string Summary(string tool, JsonElement? input) =>
        AgentText.Line(ToolCalls.Text(input, "command") ?? ToolCalls.FilePath(input) ?? ToolCalls.Text(input, "url")
            ?? ToolCalls.Text(input, "query") ?? ToolCalls.Text(input, "description")) ?? Name(tool);

    /// <summary>
    /// Every field of the tool input, complete, with hidden characters made visible. The command comes first; the
    /// description after it is the agent's own claim about the command, and is labeled that way. Every line of a value
    /// is marked with <see cref="ValueMark"/>, so that a value cannot contain what looks like the next label.
    /// </summary>
    private static string Detail(JsonElement? input)
    {
        if (input is not { } o) return "";
        var text = new StringBuilder();
        foreach (var p in o.EnumerateObject().OrderBy(p => p.Name switch { "command" or "file_path" => 0, "description" => 2, _ => 1 }))
        {
            if (text.Length > 0) text.Append("\n\n");
            text.Append(p.Name == "description" ? "description (written by the agent)" : AgentText.Visible(p.Name).ReplaceLineEndings("⟦U+000A⟧")).Append('\n');
            text.Append(ValueMark).Append(AgentText.Visible(ValueText(p.Value)).ReplaceLineEndings("\n" + ValueMark));
        }
        return text.ToString();
    }

    private const string ValueMark = "│ ";

    private static string RawText(JsonElement? input) =>
        input is { } o ? string.Join('\n', o.EnumerateObject().Where(p => p.Name != "description").Select(p => ValueText(p.Value))) : "";

    private static string ValueText(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String) return value.GetString()!;
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })) value.WriteTo(w);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string? Text(JsonElement p, string name) => ToolCalls.Text(p, name);

    private static JsonElement? Object(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;
}
