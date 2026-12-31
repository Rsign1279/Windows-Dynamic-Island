using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Island.Core.Platform;

namespace Island.Core.Agents;

/// <param name="HookPath">Full path of island-hook.exe.</param>
/// <param name="GetVariable">Reads an environment variable.</param>
/// <param name="ShortPath">Gives a path without spaces for one that has them, where the file system has one.</param>
public sealed record IntegrationEnvironment(
    string Home, string HookPath, bool IsWindows, Func<string, string?> GetVariable, Func<string, string?> ShortPath);

/// <inheritdoc cref="IAgentIntegrationManager"/>
public sealed class AgentIntegrationManager(IntegrationEnvironment env, ILog log) : IAgentIntegrationManager
{
    private sealed record Definition(
        string Id, AgentProvider Provider, string Name, string Description, string Folder, string FileName, string Command,
        Func<JsonObject, IntegrationStatus> Status, Action<JsonObject> Install, Action<JsonObject> Remove, string InstalledMessage);

    private readonly SemaphoreSlim _gate = new(1);

    private string Folder(string variable, string name) =>
        env.GetVariable(variable) is { Length: > 0 } custom ? custom : Path.Combine(env.Home, name);

    private Definition[] Definitions()
    {
        Dictionary<string, JsonObject> claude = HookConfig.Claude(env.HookPath, allEvents: true), basic = HookConfig.Claude(env.HookPath, allEvents: false);
        var codex = HookConfig.Codex(env.HookPath, env.IsWindows);
        var gemini = HookConfig.Gemini(env.HookPath, env.IsWindows);
        var shellPath = HookConfig.ShellPath(env.HookPath) ?? (env.ShortPath(env.HookPath) is { } s ? HookConfig.ShellPath(s) : null);
        // Gemini CLI replaces the home folder with GEMINI_CLI_HOME, and then appends ".gemini".
        var geminiHome = env.GetVariable("GEMINI_CLI_HOME") is { Length: > 0 } home ? home : env.Home;
        return
        [
            new("claude", AgentProvider.ClaudeCode, "Claude Code",
                "Shows sessions on this PC and lets you allow or deny permission requests here. Claude Code's own prompt stays available.",
                Folder("CLAUDE_CONFIG_DIR", ".claude"), "settings.json", "claude",
                r => HookConfig.Status(r, claude) == IntegrationStatus.Outdated ? HookConfig.Status(r, basic) : HookConfig.Status(r, claude),
                r => HookConfig.Install(r, ClaudeSupportsAllEvents() ? claude : basic), HookConfig.Remove,
                "Installed. New Claude Code sessions will appear here."),
            new("claude-statusline", AgentProvider.ClaudeCode, "Claude Code usage limits",
                "Reads your plan's usage limits, session cost and context size through Claude Code's status line. A status line you already have keeps working.",
                Folder("CLAUDE_CONFIG_DIR", ".claude"), "settings.json", "claude",
                r => HookConfig.StatusLineStatus(r, shellPath),
                r => HookConfig.InstallStatusLine(r, shellPath ?? throw new ConfigException("Island is installed in a folder whose name a status line command cannot contain.")),
                HookConfig.RemoveStatusLine,
                "Installed. Limits appear after the next answer in Claude Code."),
            new("codex", AgentProvider.Codex, "Codex",
                "Shows sessions on this PC and lets you allow or deny permission requests here. Codex waits up to 30 seconds for Island before it shows its own prompt.",
                Folder("CODEX_HOME", ".codex"), "hooks.json", "codex",
                r => HookConfig.Status(r, codex ?? []),
                r => HookConfig.Install(r, codex ?? throw new ConfigException("Island is installed in a folder whose name a Codex hook cannot contain. Characters such as $ and % do not work.")),
                HookConfig.Remove,
                "Installed. Codex runs new hooks only after you trust them: enter /hooks in Codex."),
            new("gemini", AgentProvider.GeminiCli, "Gemini CLI",
                "Shows sessions on this PC and tells you when Gemini CLI asks for permission. You answer in Gemini CLI, which has no way to accept an answer from another program.",
                Path.Combine(geminiHome, ".gemini"), "settings.json", "gemini",
                r => HookConfig.Status(r, gemini), r => HookConfig.Install(r, gemini), HookConfig.Remove,
                "Installed. Restart Gemini CLI to apply."),
        ];
    }

    public Task<IReadOnlyList<AgentIntegration>> ListAsync(CancellationToken ct = default) => Task.Run<IReadOnlyList<AgentIntegration>>(() =>
        [.. Definitions().Select(d =>
        {
            var path = Path.Combine(d.Folder, d.FileName);
            var (status, problem) = Inspect(d, path);
            return new AgentIntegration(d.Id, d.Provider, d.Name, status, d.Description, path, problem);
        })], ct);

    private (IntegrationStatus, string?) Inspect(Definition d, string path)
    {
        if (!IsPresent(d)) return (IntegrationStatus.ToolNotFound, null);
        try
        {
            var root = JsonConfigFile.Load(path).Root;
            var status = d.Status(root);
            var off = root["disableAllHooks"] is JsonValue v && v.TryGetValue(out bool disabled) && disabled && status != IntegrationStatus.NotInstalled;
            return (status, off ? "Hooks are turned off in this file (\"disableAllHooks\")." : null);
        }
        catch (Exception e) when (IsExpected(e)) { return (IntegrationStatus.Error, Explain(e)); }
    }

    private bool IsPresent(Definition d) => Directory.Exists(d.Folder) || FindProgram(d.Command) is not null;

    private string? FindProgram(string name)
    {
        // Claude Code's own installer uses this folder; an app that was already running does not see it in PATH yet.
        var folders = (env.GetVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Append(Path.Combine(env.Home, ".local", "bin")).Where(Path.IsPathFullyQualified);
        string[] extensions = env.IsWindows ? [".exe", ".cmd"] : [""];
        return folders.SelectMany(folder => extensions.Select(e => Path.Combine(folder, name + e))).FirstOrDefault(File.Exists);
    }

    /// <summary>False when the version is not known, for example because only the editor extension is installed.</summary>
    private bool ClaudeSupportsAllEvents()
    {
        if (FindProgram("claude") is not { } program || ReadVersion(program) is not { } version) return false;
        return version >= HookConfig.ClaudeMinimum ? true
            : throw new ConfigException($"Claude Code {version} is too old. Island needs {HookConfig.ClaudeMinimum} or later; run \"claude update\".");
    }

    private static Version? ReadVersion(string program)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program, "--version")
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
            })!;
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync(); // For example "2.1.358 (Claude Code)".
            if (process.WaitForExit(TimeSpan.FromSeconds(10)) && output.Wait(TimeSpan.FromSeconds(1)))
                return Version.TryParse(output.Result.Split(' ')[0].Trim(), out var version) ? version : null;
            process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        return null;
    }

    public Task<IntegrationResult> InstallAsync(string id, CancellationToken ct = default) => ChangeAsync(id, install: true, ct);

    public Task<IntegrationResult> UninstallAsync(string id, CancellationToken ct = default) => ChangeAsync(id, install: false, ct);

    private async Task<IntegrationResult> ChangeAsync(string id, bool install, CancellationToken ct)
    {
        if (Definitions().FirstOrDefault(d => d.Id == id) is not { } d) return new(false, "Unknown integration.");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { return await Task.Run(() => Change(d, install), ct).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    private IntegrationResult Change(Definition d, bool install)
    {
        try
        {
            if (install && !IsPresent(d)) return new(false, $"{d.Name} was not found on this PC.");
            if (install && !File.Exists(env.HookPath)) return new(false, "island-hook.exe is missing. Reinstall Island.");
            var file = JsonConfigFile.Load(Path.Combine(d.Folder, d.FileName));
            var before = file.Root.DeepClone();
            d.Status(file.Root); // Checks the structure first.
            (install ? d.Install : d.Remove)(file.Root);
            var backup = JsonNode.DeepEquals(before, file.Root) ? null : file.Save();
            log.Info("agents", $"{(install ? "Installed" : "Removed")} integration {d.Id}");
            return new(true, install ? d.InstalledMessage : "Removed.", backup);
        }
        catch (Exception e) when (IsExpected(e))
        {
            log.Error("agents", $"Changing integration {d.Id} failed ({e.GetType().Name})");
            return new(false, Explain(e));
        }
    }

    private static bool IsExpected(Exception e) => e is ConfigException or IOException or UnauthorizedAccessException or InvalidOperationException;

    private static string Explain(Exception e) => e switch
    {
        ConfigException => e.Message,
        UnauthorizedAccessException => "Access to the file was denied.",
        IOException => "The file could not be read or written.",
        _ => "The file contains text that Island cannot preserve.",
    };
}
