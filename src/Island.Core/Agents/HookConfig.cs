using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Island.Core.Ipc;

namespace Island.Core.Agents;

/// <summary>The hooks Island needs in an agent's configuration, and how to add and remove them without touching others.</summary>
internal static partial class HookConfig
{
    /// <summary>
    /// The first version known to pass "args" to a hook. Up to 2.1.90 at least, an event name that Claude Code does not know
    /// also makes it ignore every hook in the file, the user's own included.
    /// </summary>
    public static readonly Version ClaudeMinimum = new(2, 1, 140);

    /// <summary>
    /// Claude Code runs the program directly ("args"), so its path needs no quoting for a shell.
    /// Without <paramref name="allEvents"/>, only events that old versions know, too.
    /// </summary>
    public static Dictionary<string, JsonObject> Claude(string hook, bool allEvents)
    {
        // Frequent events run in the background so that they never delay a tool call. Those at the end of a turn or
        // session do not, because Claude Code may exit before a background hook has run.
        var background = new List<string> { "SessionStart", "PreToolUse", "PostToolUse", "PostToolUseFailure", "Notification", "PreCompact" };
        var waiting = new Dictionary<string, int?>
        {
            ["UserPromptSubmit"] = 5, ["PermissionRequest"] = HookTimeout("claude"), ["Stop"] = 5, ["SessionEnd"] = null,
        };
        if (allEvents)
        {
            background.AddRange(["PermissionDenied", "Elicitation", "ElicitationResult", "PostCompact"]);
            waiting["StopFailure"] = 5;
            waiting["Interrupt"] = 5;
        }
        JsonObject Handler() => new() { ["type"] = "command", ["command"] = hook, ["args"] = new JsonArray("claude") };
        var all = new Dictionary<string, JsonObject>();
        foreach (var name in background)
        {
            all[name] = Handler();
            all[name]["async"] = true;
        }
        foreach (var (name, timeout) in waiting)
        {
            all[name] = Handler();
            if (timeout is { } t) all[name]["timeout"] = t;
        }
        return all;
    }

    /// <summary>Codex shows the status message while it waits. Null when no command line can hold the path.</summary>
    public static Dictionary<string, JsonObject>? Codex(string hook, bool windows)
    {
        if (Quote(hook, windows) is not { } program) return null;
        var command = $"{program} codex";
        JsonObject Handler(int timeout, string? status = null)
        {
            var h = new JsonObject { ["type"] = "command", ["command"] = command, ["timeout"] = timeout };
            if (status is not null) h["statusMessage"] = status;
            return h;
        }
        return new()
        {
            ["SessionStart"] = Handler(5), ["UserPromptSubmit"] = Handler(5), ["PreToolUse"] = Handler(5), ["PostToolUse"] = Handler(5),
            ["PermissionRequest"] = Handler(HookTimeout("codex"), "Waiting for ISLAND"),
            ["PreCompact"] = Handler(5), ["PostCompact"] = Handler(5), ["Stop"] = Handler(5),
            ["Interrupt"] = Handler(3), ["SessionEnd"] = Handler(3),
        };

        static string? Quote(string path, bool windows)
        {
            if (PlainPath().IsMatch(path)) return path;
            if (!windows) return $"'{path.Replace("'", "'\\''")}'";
            // Codex uses PowerShell, or cmd.exe where it finds none. PowerShell takes a line that starts with a quote for a text
            // instead of a program, and cmd.exe does not know PowerShell's "&". Both accept a quote that opens inside the path.
            if (path.AsSpan().IndexOfAny("$`%\"\u201C\u201D\u201E") >= 0) return null; // Special to one of them even in quotes.
            var folder = path.LastIndexOf('\\', SpecialCharacter().Match(path).Index) + 1;
            return folder == 0 ? null : $"{path[..folder]}\"{path[folder..]}\"";
        }
    }

    /// <summary>Gemini CLI runs the line with PowerShell on Windows, and counts timeouts in milliseconds.
    /// Its PreCompress event is left out: it comes with every turn, whether or not anything is compressed.</summary>
    public static Dictionary<string, JsonObject> Gemini(string hook, bool windows)
    {
        // PowerShell ends a quoted text at typographic quotes too.
        var command = windows ? $"& '{Regex.Replace(hook, "['\u2018-\u201B]", "$0$0")}' gemini" : $"'{hook.Replace("'", "'\\''")}' gemini";
        return new[] { "SessionStart", "SessionEnd", "BeforeAgent", "AfterAgent", "BeforeTool", "AfterTool", "Notification" }
            .ToDictionary(e => e, _ => new JsonObject { ["type"] = "command", ["name"] = "island", ["command"] = command, ["timeout"] = 5000 });
    }

    /// <summary>Seconds. Longer than the hook waits, so that Island gives up before the agent does.</summary>
    private static int HookTimeout(string provider) => (int)HookProtocol.DecisionTime(provider).TotalSeconds + 10;

    /// <summary>Throws <see cref="ConfigException"/> when "hooks" does not have the documented shape.</summary>
    public static IntegrationStatus Status(JsonObject root, Dictionary<string, JsonObject> wanted)
    {
        var found = Handlers(root).Where(h => IsIsland(h.Handler)).ToList();
        if (found.Count == 0) return IntegrationStatus.NotInstalled;
        return found.Count == wanted.Count && found.All(h =>
            h.Group["matcher"] is null && wanted.TryGetValue(h.Event, out var w) && JsonNode.DeepEquals(w, h.Handler))
            ? IntegrationStatus.Installed : IntegrationStatus.Outdated;
    }

    public static void Install(JsonObject root, Dictionary<string, JsonObject> wanted)
    {
        Remove(root);
        if (root["hooks"] is not JsonObject hooks) root["hooks"] = hooks = [];
        foreach (var (name, handler) in wanted)
        {
            if (hooks[name] is not JsonArray groups) hooks[name] = groups = [];
            groups.Add((JsonNode)new JsonObject { ["hooks"] = new JsonArray(handler.DeepClone()) });
        }
    }

    /// <summary>Removes Island's handlers, and the containers that this leaves empty.</summary>
    public static void Remove(JsonObject root)
    {
        foreach (var (name, groups, group, handlers, handler) in Handlers(root).Where(h => IsIsland(h.Handler)).ToList())
        {
            handlers.Remove(handler);
            if (handlers.Count == 0) groups.Remove(group);
            if (groups.Count == 0) ((JsonObject)root["hooks"]!).Remove(name);
            if (root["hooks"] is JsonObject { Count: 0 }) root.Remove("hooks");
        }
    }

    private static IEnumerable<(string Event, JsonArray Groups, JsonObject Group, JsonArray Handlers, JsonNode Handler)> Handlers(JsonObject root)
    {
        var unexpected = new ConfigException("The \"hooks\" section has an unexpected structure.");
        if (root["hooks"] is not { } node) yield break;
        foreach (var (name, value) in node as JsonObject ?? throw unexpected)
        {
            // Codex and Gemini CLI keep other settings than events here, too.
            if (value is not JsonArray groups) continue;
            foreach (var g in groups)
            {
                if (g is not JsonObject group || group["hooks"] is not JsonArray handlers) continue;
                foreach (var h in handlers)
                    if (h is not null) yield return (name, groups, group, handlers, h);
            }
        }
    }

    /// <summary>Recognizes hooks of any Island version, wherever it was installed.</summary>
    private static bool IsIsland(JsonNode handler) =>
        handler is JsonObject o && o["command"] is JsonValue v && v.TryGetValue(out string? command) && IslandCommand().IsMatch(command);

    // ---- Claude Code's "statusLine" setting

    public static IntegrationStatus StatusLineStatus(JsonObject root, string? hook) =>
        root["statusLine"] is not { } line || !IsIsland(line) ? IntegrationStatus.NotInstalled
        : hook is not null && line["command"]!.GetValue<string>().StartsWith($"{hook} statusline", StringComparison.Ordinal) ? IntegrationStatus.Installed
        : IntegrationStatus.Outdated;

    /// <param name="hook">A path that Git Bash and PowerShell both accept without quotes; see <see cref="ShellPath"/>.</param>
    public static void InstallStatusLine(JsonObject root, string hook)
    {
        RemoveStatusLine(root);
        var previous = root["statusLine"];
        if (previous is not null and not JsonObject) throw new ConfigException("The \"statusLine\" setting has an unexpected structure.");
        // Keep options such as "padding", which apply to the output that is passed through.
        var line = previous?.DeepClone().AsObject() ?? new JsonObject { ["type"] = "command" };
        line["command"] = previous is null ? $"{hook} statusline" : $"{hook} statusline --previous {Base64Url.EncodeToString(Bytes(previous))}";
        root["statusLine"] = line;
    }

    /// <summary>Puts back what the user had. Does nothing when the status line is not Island's.</summary>
    public static void RemoveStatusLine(JsonObject root)
    {
        if (root["statusLine"] is not { } line || !IsIsland(line)) return;
        root.Remove("statusLine");
        if (line["command"]!.GetValue<string>().Split(" --previous ") is not [_, var encoded]) return;
        try { root["statusLine"] = JsonNode.Parse(Base64Url.DecodeFromChars(encoded.Trim())); }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            throw new ConfigException("The previous status line could not be restored. Restore it from the backup next to the file.");
        }
    }

    /// <summary>The path with forward slashes, or null if a shell would need quotes.</summary>
    public static string? ShellPath(string path) =>
        path.Replace('\\', '/') is var p && PlainPath().IsMatch(p) ? p : null;

    private static byte[] Bytes(JsonNode node)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer)) node.WriteTo(w);
        return buffer.ToArray();
    }

    [GeneratedRegex(@"(^|[\\/""'\s])island-hook(\.exe)?([""'\s]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IslandCommand();

    // "~" occurs in short names such as PROGRA~1. Shells only expand it at the start of a word.
    [GeneratedRegex(@"\A[\w.:/\\-][\w.:/\\~-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainPath();

    [GeneratedRegex(@"[^\w.:/\\~-]", RegexOptions.CultureInvariant)]
    private static partial Regex SpecialCharacter();
}
