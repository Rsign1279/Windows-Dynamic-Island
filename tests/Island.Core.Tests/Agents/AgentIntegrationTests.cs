using System.Text;
using System.Text.Json.Nodes;
using Island.Core.Agents;
using Island.Core.Platform;

namespace Island.Core.Tests.Agents;

public sealed class AgentIntegrationTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("island-it").FullName;
    private readonly string _hook;
    private readonly Dictionary<string, string> _env = [];

    public AgentIntegrationTests()
    {
        _hook = Path.Combine(_home, "app", "island-hook.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(_hook)!);
        File.WriteAllText(_hook, "");
        foreach (var folder in new[] { ".claude", ".codex", ".gemini" }) Directory.CreateDirectory(Path.Combine(_home, folder));
    }

    public void Dispose() => Directory.Delete(_home, recursive: true);

    private AgentIntegrationManager Manager(string? hook = null, bool windows = false) =>
        new(new(_home, hook ?? _hook, windows, _env.GetValueOrDefault, _ => null), NullLog.Instance);

    private string ConfigPath(string id) => Path.Combine(_home, id switch
    {
        "codex" => ".codex/hooks.json", "gemini" => ".gemini/settings.json", _ => ".claude/settings.json",
    });

    private static async Task<AgentIntegration> Get(AgentIntegrationManager m, string id) => (await m.ListAsync()).Single(i => i.Id == id);

    public static TheoryData<string> Ids => ["claude", "claude-statusline", "codex", "gemini"];

    private const string UserSettings = """
        {
            "$schema": "https://json.schemastore.org/claude-code-settings.json",
            "model": "opus",
            "big": 12345678901234567890.10,
            "note": "日本語 <b> & 'q'",
            "hooks": {
                "PreToolUse": [
                    {
                        "matcher": "Bash",
                        "hooks": [
                            { "type": "command", "command": "my-guard.sh" }
                        ]
                    }
                ]
            },
            "statusLine": { "type": "command", "command": "~/.claude/line.sh \"a b\" | cat", "padding": 2 }
        }
        """;

    [Theory, MemberData(nameof(Ids))]
    public async Task Installs_repeats_and_removes_without_a_trace(string id)
    {
        var path = ConfigPath(id);
        var original = UserSettings.ReplaceLineEndings("\r\n") + "\r\n";
        File.WriteAllText(path, original);
        var m = Manager();
        Assert.Equal(IntegrationStatus.NotInstalled, (await Get(m, id)).Status);

        var first = await m.InstallAsync(id);
        Assert.True(first.Success, first.Message);
        Assert.Equal(original, File.ReadAllText(first.BackupPath!));
        Assert.Equal(IntegrationStatus.Installed, (await Get(m, id)).Status);
        var installed = File.ReadAllText(path);
        Assert.Contains("my-guard.sh", installed);
        Assert.Contains("12345678901234567890.10", installed);
        Assert.Contains("日本語 <b> & 'q'", installed);
        Assert.DoesNotContain("\n", installed.Replace("\r\n", ""));
        Assert.Contains("\r\n    \"model\"", installed);

        var second = await m.InstallAsync(id);
        Assert.Equal((true, null), (second.Success, second.BackupPath));
        Assert.Equal(installed, File.ReadAllText(path));

        Assert.True((await m.UninstallAsync(id)).Success);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(original), JsonNode.Parse(File.ReadAllText(path))));
        Assert.Equal(IntegrationStatus.NotInstalled, (await Get(m, id)).Status);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
    }

    [Theory, MemberData(nameof(Ids))]
    public async Task Creates_a_missing_file_and_leaves_an_empty_object(string id)
    {
        var m = Manager();
        Assert.Null((await m.InstallAsync(id)).BackupPath);
        Assert.Equal(IntegrationStatus.Installed, (await Get(m, id)).Status);
        await m.UninstallAsync(id);
        Assert.Equal("{}", File.ReadAllText(ConfigPath(id)).Trim());
    }

    [Theory]
    [InlineData("{ \"a\": 1, }")]
    [InlineData("{ // comment\n \"a\": 1 }")]
    [InlineData("{ \"a\": 1, \"a\": 2 }")]
    [InlineData("[]")]
    [InlineData("{ \"hooks\": [] }")]
    [InlineData("{ \"hooks\": 5 }")]
    [InlineData("{ \"a\": 1")]
    public async Task Refuses_what_it_cannot_preserve(string content)
    {
        foreach (var id in new[] { "claude", "codex", "gemini" })
        {
            File.WriteAllText(ConfigPath(id), content);
            var m = Manager();
            var entry = await Get(m, id);
            Assert.Equal(IntegrationStatus.Error, entry.Status);
            Assert.NotNull(entry.Problem);
            Assert.False((await m.InstallAsync(id)).Success);
            Assert.False((await m.UninstallAsync(id)).Success);
            Assert.Equal(content, File.ReadAllText(ConfigPath(id)));
        }
    }

    [Fact]
    public async Task Moved_or_edited_hooks_are_outdated_and_get_repaired()
    {
        await Manager("/old/place/island-hook.exe".Replace("/old/place", Path.GetDirectoryName(_hook)!)).InstallAsync("claude");
        var moved = Path.Combine(_home, "new place", "island-hook.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        File.WriteAllText(moved, "");
        var m = Manager(moved);
        Assert.Equal(IntegrationStatus.Outdated, (await Get(m, "claude")).Status);
        await m.InstallAsync("claude");
        Assert.Equal(IntegrationStatus.Installed, (await Get(m, "claude")).Status);
        Assert.DoesNotContain(_hook, File.ReadAllText(ConfigPath("claude")));
    }

    [Fact]
    public async Task Keeps_a_users_hook_that_shares_a_group_with_ours()
    {
        await Manager().InstallAsync("claude");
        var root = JsonNode.Parse(File.ReadAllText(ConfigPath("claude")))!;
        root["hooks"]!["Stop"]![0]!["hooks"]!.AsArray().Add((JsonNode)new JsonObject { ["type"] = "command", ["command"] = "say done" });
        File.WriteAllText(ConfigPath("claude"), root.ToJsonString());
        await Manager().UninstallAsync("claude");
        Assert.Equal("""{"hooks":{"Stop":[{"hooks":[{"type":"command","command":"say done"}]}]}}""",
            JsonNode.Parse(File.ReadAllText(ConfigPath("claude")))!.ToJsonString());
    }

    [Fact]
    public async Task Other_programs_with_similar_names_are_not_ours()
    {
        var content = """{"hooks":{"Stop":[{"hooks":[{"type":"command","command":"my-island-hook"},{"type":"command","command":"/x/island-hooks run"}]}]}}""";
        File.WriteAllText(ConfigPath("claude"), content);
        Assert.Equal(IntegrationStatus.NotInstalled, (await Get(Manager(), "claude")).Status);
        await Manager().UninstallAsync("claude");
        Assert.Equal(content, File.ReadAllText(ConfigPath("claude")));
    }

    [Fact]
    public async Task Follows_a_symbolic_link()
    {
        if (OperatingSystem.IsWindows()) return; // Creating links needs a privilege there.
        var target = Path.Combine(_home, "dotfiles.json");
        File.WriteAllText(target, "{}");
        File.CreateSymbolicLink(ConfigPath("claude"), target);
        Assert.True((await Manager().InstallAsync("claude")).Success);
        Assert.NotNull(new FileInfo(ConfigPath("claude")).LinkTarget);
        Assert.Contains("island-hook", File.ReadAllText(target));
    }

    [Fact]
    public void Does_not_overwrite_a_change_made_meanwhile()
    {
        File.WriteAllText(ConfigPath("claude"), "{}");
        var file = JsonConfigFile.Load(ConfigPath("claude"));
        file.Root["x"] = 1;
        File.WriteAllText(ConfigPath("claude"), """{"model":"new"}""");
        Assert.Throws<ConfigException>(() => file.Save());
        Assert.Equal("""{"model":"new"}""", File.ReadAllText(ConfigPath("claude")));
    }

    [Fact]
    public void Keeps_a_byte_order_mark()
    {
        File.WriteAllText(ConfigPath("claude"), """{"a":1}""", new UTF8Encoding(true));
        var file = JsonConfigFile.Load(ConfigPath("claude"));
        file.Root["b"] = 2;
        file.Save();
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(ConfigPath("claude"))[..3]);
    }

    [Fact]
    public void Keeps_a_limited_number_of_backups()
    {
        File.WriteAllText(ConfigPath("claude"), "{}");
        for (var i = 0; i < 9; i++)
        {
            var file = JsonConfigFile.Load(ConfigPath("claude"));
            file.Root["n"] = i;
            Thread.Sleep(2);
            file.Save();
        }
        var backups = Directory.GetFiles(Path.Combine(_home, ".claude"), "*.island-backup-*");
        Assert.Equal(5, backups.Length);
        Assert.Contains("\"n\": 7", File.ReadAllText(backups.Max(StringComparer.Ordinal)!));
    }

    [Fact]
    public async Task Reports_missing_agents_and_a_missing_hook_program()
    {
        Directory.Delete(Path.Combine(_home, ".codex"));
        Assert.Equal(IntegrationStatus.ToolNotFound, (await Get(Manager(), "codex")).Status);
        Assert.False((await Manager().InstallAsync("codex")).Success);
        Assert.False(Directory.Exists(Path.Combine(_home, ".codex")));
        Assert.False((await Manager("/nowhere/island-hook.exe").InstallAsync("claude")).Success);
        Assert.False((await Manager().InstallAsync("nonsense")).Success);
    }

    [Fact]
    public async Task Honors_custom_configuration_folders()
    {
        _env["CLAUDE_CONFIG_DIR"] = Path.Combine(_home, "elsewhere");
        Directory.CreateDirectory(_env["CLAUDE_CONFIG_DIR"]);
        await Manager().InstallAsync("claude");
        Assert.True(File.Exists(Path.Combine(_home, "elsewhere", "settings.json")));
        Assert.False(File.Exists(ConfigPath("claude")));
    }

    [Theory]
    [InlineData("2.1.358 (Claude Code)", true, true)]
    [InlineData("2.1.90 (Claude Code)", false, false)]
    [InlineData("nonsense", true, false)]
    public async Task Chooses_events_by_the_version_of_claude(string version, bool success, bool all)
    {
        if (OperatingSystem.IsWindows()) return; // Uses a shell script as a stand-in for the program.
        var bin = Directory.CreateDirectory(Path.Combine(_home, "bin")).FullName;
        File.WriteAllText(Path.Combine(bin, "claude"), $"#!/bin/sh\necho '{version}'\n");
        File.SetUnixFileMode(Path.Combine(bin, "claude"), (UnixFileMode)0b111_101_101);
        _env["PATH"] = bin;
        var result = await Manager().InstallAsync("claude");
        Assert.Equal(success, result.Success);
        Assert.Equal(success, File.Exists(ConfigPath("claude")));
        if (!success) return;
        Assert.Equal(all, File.ReadAllText(ConfigPath("claude")).Contains("Interrupt"));
        Assert.Equal(IntegrationStatus.Installed, (await Get(Manager(), "claude")).Status);
    }

    [Fact]
    public void Quotes_paths_for_each_shell()
    {
        const string plain = @"C:\Island\island-hook.exe", spaced = @"C:\Users\Ann O'Neil & Co\island-hook.exe";
        static string Command(Dictionary<string, JsonObject>? hooks) => hooks!["SessionStart"]["command"]!.GetValue<string>();
        Assert.Equal(plain + " codex", Command(HookConfig.Codex(plain, true)));
        Assert.Equal("""C:\Users\"Ann O'Neil & Co\island-hook.exe" codex""", Command(HookConfig.Codex(spaced, true)));
        Assert.Equal("""\\server\apps\"my tools\island-hook.exe" codex""", Command(HookConfig.Codex(@"\\server\apps\my tools\island-hook.exe", true)));
        foreach (var special in "$`%\u201C") Assert.Null(HookConfig.Codex($@"C:\a{special}b\island-hook.exe", true));
        Assert.Equal(@"& 'C:\Users\Ann O''Neil & Co\island-hook.exe' gemini", Command(HookConfig.Gemini(spaced, true)));
        Assert.Equal("& 'C:\\x\u2019\u2019; calc\\island-hook.exe' gemini", Command(HookConfig.Gemini("C:\\x\u2019; calc\\island-hook.exe", true)));
        Assert.Equal(spaced, Command(HookConfig.Claude(spaced, true)));
        Assert.Equal("C:/Island/island-hook.exe", HookConfig.ShellPath(plain));
        Assert.Null(HookConfig.ShellPath(spaced));
    }

    [Fact]
    public async Task Codex_is_refused_when_no_command_line_can_hold_the_path()
    {
        var hook = Path.Combine(_home, "100%", "island-hook.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        File.WriteAllText(hook, "");
        var manager = Manager(hook, windows: true);
        var result = await manager.InstallAsync("codex");
        Assert.False(result.Success);
        Assert.Contains("folder", result.Message);
        Assert.False(File.Exists(ConfigPath("codex")));
        Assert.Equal(IntegrationStatus.NotInstalled, (await Get(manager, "codex")).Status);
    }

    [Fact]
    public async Task Status_line_needs_a_path_without_spaces()
    {
        var spaced = Path.Combine(_home, "a b", "island-hook.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(spaced)!);
        File.WriteAllText(spaced, "");
        Assert.False((await Manager(spaced).InstallAsync("claude-statusline")).Success);
        Assert.False(File.Exists(ConfigPath("claude")));
        var withShortPath = new AgentIntegrationManager(new(_home, spaced, true, _ => null, _ => @"C:\AB~1\island-hook.exe"), NullLog.Instance);
        Assert.True((await withShortPath.InstallAsync("claude-statusline")).Success);
        Assert.Contains("C:/AB~1/island-hook.exe statusline", File.ReadAllText(ConfigPath("claude")));
    }

    [Fact]
    public async Task Hooks_and_status_line_are_independent()
    {
        var m = Manager();
        await m.InstallAsync("claude");
        await m.InstallAsync("claude-statusline");
        await m.UninstallAsync("claude");
        Assert.Equal(IntegrationStatus.Installed, (await Get(m, "claude-statusline")).Status);
        Assert.Equal(IntegrationStatus.NotInstalled, (await Get(m, "claude")).Status);
    }
}
