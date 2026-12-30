using System.Text.Json;
using System.Text.RegularExpressions;

namespace Island.Core.Agents;

/// <summary>What a tool call means for the UI. Anything not clearly recognized is a plain "running a tool".</summary>
internal static partial class ToolCalls
{
    private static readonly HashSet<string> EditTools =
        ["Write", "Edit", "MultiEdit", "NotebookEdit", "apply_patch", "write_file", "replace"];
    private static readonly HashSet<string> ShellTools = ["Bash", "PowerShell", "run_shell_command"];
    private static readonly HashSet<string> ReadTools = ["Read", "read_file"];
    private static readonly HashSet<string> SearchTools = ["Grep", "Glob", "grep_search", "glob", "WebSearch", "google_web_search"];

    public static bool IsShell(string tool) => ShellTools.Contains(tool);

    public static AgentState Classify(string tool, JsonElement? input) =>
        EditTools.Contains(tool) ? AgentState.EditingFiles
        : IsShell(tool) && Text(input, "command") is { } command && RunsTests(command) ? AgentState.RunningTests
        : AgentState.RunningTools;

    /// <summary>True only when a command of the line itself is a known test runner, not when one is merely mentioned.</summary>
    public static bool RunsTests(string command)
    {
        if (command.Contains("<<", StringComparison.Ordinal)) return false; // A here-document may contain anything.
        return Segments(command).Any(s => TestRunner().IsMatch(s));
    }

    /// <summary>Splits a shell line at unquoted separators.</summary>
    private static IEnumerable<string> Segments(string command)
    {
        var start = 0;
        var quote = '\0';
        for (var i = 0; i < command.Length; i++)
        {
            var c = command[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; }
            else if (c is '"' or '\'') quote = c;
            else if (c is ';' or '&' or '|' or '\n')
            {
                yield return command[start..i];
                start = i + 1;
            }
        }
        yield return command[start..];
    }

    [GeneratedRegex("""
        ^\s*(\w+=\S*\s+)*(
          dotnet\s+test
          | (npm|pnpm|yarn|bun)\s+(run\s+)?(test|t)(:\S+)?
          | (npx|pnpx|bunx|yarn|pnpm\s+exec)\s+(jest|vitest|mocha|playwright\s+test)
          | (jest|vitest|mocha|rspec|phpunit|ctest|pytest|tox)
          | (python3?|py|uv\s+run|poetry\s+run)\s+(-m\s+)?(pytest|unittest)
          | (cargo|go|deno|swift|mix|flutter|dart)\s+test
          | cargo\s+nextest\s+run
          | (\./|\.\\)?(mvnw?|gradlew?)(\.cmd|\.bat)?\s+([\w:-]*:)?test
          | make\s+(test|check)
        )(\s|$)
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex TestRunner();

    /// <summary>A short description for the session list.</summary>
    public static string Activity(string tool, JsonElement? input)
    {
        string? file = FileName(input), text;
        if (IsShell(tool)) text = Text(input, "description") ?? Text(input, "command");
        else if (EditTools.Contains(tool)) text = file is null ? "Editing files" : $"Editing {file}";
        else if (ReadTools.Contains(tool)) text = file is null ? "Reading files" : $"Reading {file}";
        else if (SearchTools.Contains(tool)) text = (Text(input, "pattern") ?? Text(input, "query")) is { } q ? $"Searching for {q}" : "Searching";
        else if (tool is "Agent" or "Task" or "invoke_agent") text = Text(input, "description") is { } d ? $"Subagent: {d}" : "Running a subagent";
        else text = DisplayName(tool);
        return AgentText.Line(text, 120) ?? tool;
    }

    /// <summary>"mcp__github__create_issue" becomes "github: create_issue".</summary>
    public static string DisplayName(string tool) =>
        tool.Split("__") is ["mcp", var server, .. { Length: > 0 } rest] ? $"{server}: {string.Join("__", rest)}" : tool;

    /// <summary>The argument that identifies a call. Permission requests carry no call id to match later events with.</summary>
    public static string Key(string tool, JsonElement? input)
    {
        string[] identifying = ["command", "file_path", "path", "notebook_path", "url", "query", "pattern"];
        var argument = identifying.Select(n => Text(input, n)).FirstOrDefault(t => t is not null) ?? "";
        // The hook relays at most 1000 characters of a field in ordinary events.
        return $"{tool}\n{(argument.Length > 900 ? argument[..900] : argument)}";
    }

    /// <summary>
    /// Whether to draw extra attention to a request. This only finds well-known patterns: a request that is not flagged
    /// is not thereby safe, and the UI must not suggest so.
    /// </summary>
    public static bool IsSensitive(string tool, JsonElement? input, string detail) =>
        AgentText.HasHidden(detail)
        || (IsShell(tool) ? Dangerous().IsMatch(detail) : SensitivePath().IsMatch(FilePath(input) ?? ""))
        || Text(input, "sandbox_permissions") is "require_escalated" or "with_additional_permissions";

    [GeneratedRegex("""
        \brm\s+-\w*[rf] | \b(del|erase|rd|rmdir)\s+/ | \bRemove-Item\b | \bformat\s+[a-z]: | \bmkfs | \bdd\s+if= | \bshred\b
        | \b(sudo|doas|runas|gsudo)\b | -Verb\s+RunAs
        | \b(curl|wget|iwr|irm|Invoke-WebRequest|Invoke-RestMethod)\b[^\n]*\|\s*(ba|z|da)?sh\b
        | \b(iex|Invoke-Expression)\b | -enc(odedcommand)?\b | \beval\b | \bbase64\s+(-d|--decode)
        | \bgit\s+(push\b[^\n]*(\s-f\b|--force)|reset\s+--hard|clean\s+-\w*f|filter-branch)
        | \b(npm|pnpm|yarn|cargo|dotnet\s+nuget|gem|twine)\s+(publish|push|upload)\b
        | \breg(\.exe)?\s+(add|delete|import)\b | \bschtasks\b | \bnetsh\b | \bSet-ExecutionPolicy\b | \bchmod\s+(-R\s+)?[0-7]*777
        | \bDROP\s+(TABLE|DATABASE)\b
        | \.ssh\b | \.aws\b | \.env\b | id_rsa | \.git-credentials | \bcredentials?\b | \bcmdkey\b
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Dangerous();

    [GeneratedRegex("""
        (^|[\\/])(\.ssh|\.aws|\.gnupg|\.claude|\.codex|\.gemini|\.git|\.github|\.vscode|Startup|System32)[\\/]
        | (^|[\\/])(\.env[^\\/]*|\.gitconfig|\.npmrc|\.bashrc|\.zshrc|\.profile|profile\.ps1|hosts|authorized_keys)$
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SensitivePath();

    public static string? FilePath(JsonElement? input) =>
        Text(input, "file_path") ?? Text(input, "notebook_path") ?? Text(input, "path");

    private static string? FileName(JsonElement? input) =>
        FilePath(input)?.TrimEnd('/', '\\').Split('/', '\\')[^1] is { Length: > 0 } name ? name : null;

    public static string? Text(JsonElement? e, string name) =>
        e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
        && v.GetString() is { Length: > 0 } s && !string.IsNullOrWhiteSpace(s) ? s : null;
}
