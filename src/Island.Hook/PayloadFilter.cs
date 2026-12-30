using System.Text.Json;
using Island.Core.Ipc;

namespace Island.Hook;

/// <summary>
/// Reduces a hook payload to the fields Island shows. File contents, tool output, answers and transcript paths
/// never leave the hook process, except for what the user is asked to approve.
/// </summary>
internal static class PayloadFilter
{
    private const int MaxText = 1000;

    private static readonly HashSet<string> EventFields =
    [
        "session_id", "cwd", "hook_event_name", "source", "reason", "trigger", "tool_name", "tool_input", "agent_id",
        "agent_type", "notification_type", "message", "details", "error", "prompt", "background_tasks",
    ];

    private static readonly HashSet<string> ToolInputFields =
        ["command", "description", "file_path", "path", "notebook_path", "url", "query", "pattern"];

    // "type", "title" and "command" are what Gemini CLI reports about a pending confirmation.
    private static readonly HashSet<string> DetailFields = ["type", "title", "command", "filePath", "serverName", "toolName", "urls"];

    private static readonly HashSet<string> StatusFields = ["session_id", "cwd", "model", "cost", "context_window", "rate_limits"];

    public static JsonElement Apply(JsonElement payload, HookKind kind)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            foreach (var p in payload.EnumerateObject())
            {
                if (!(kind == HookKind.StatusLine ? StatusFields : EventFields).Contains(p.Name)) continue;
                w.WritePropertyName(p.Name);
                switch (p.Name)
                {
                    case "tool_input" when kind == HookKind.Permission: p.Value.WriteTo(w); break;
                    case "tool_input": WriteObject(w, p.Value, ToolInputFields); break;
                    case "details": WriteObject(w, p.Value, DetailFields); break;
                    case "background_tasks": WriteTaskTypes(w, p.Value); break;
                    default: Write(w, p.Value); break;
                }
            }
            w.WriteEndObject();
        }
        using var doc = JsonDocument.Parse(buffer.ToArray());
        return doc.RootElement.Clone();
    }

    private static void WriteObject(Utf8JsonWriter w, JsonElement value, HashSet<string> fields)
    {
        w.WriteStartObject();
        if (value.ValueKind == JsonValueKind.Object)
            foreach (var p in value.EnumerateObject())
                if (fields.Contains(p.Name))
                {
                    w.WritePropertyName(p.Name);
                    Write(w, p.Value);
                }
        w.WriteEndObject();
    }

    private static void WriteTaskTypes(Utf8JsonWriter w, JsonElement tasks)
    {
        w.WriteStartArray();
        if (tasks.ValueKind == JsonValueKind.Array)
            foreach (var task in tasks.EnumerateArray())
                WriteObject(w, task, ["type"]);
        w.WriteEndArray();
    }

    private static void Write(Utf8JsonWriter w, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                var text = value.GetString()!;
                // Do not cut a surrogate pair in half.
                var end = text.Length <= MaxText ? text.Length : char.IsHighSurrogate(text[MaxText - 1]) ? MaxText - 1 : MaxText;
                w.WriteStringValue(text.AsSpan(0, end));
                break;
            case JsonValueKind.Object:
                w.WriteStartObject();
                foreach (var p in value.EnumerateObject())
                {
                    w.WritePropertyName(p.Name);
                    Write(w, p.Value);
                }
                w.WriteEndObject();
                break;
            case JsonValueKind.Array:
                w.WriteStartArray();
                foreach (var item in value.EnumerateArray()) Write(w, item);
                w.WriteEndArray();
                break;
            default: value.WriteTo(w); break;
        }
    }
}
