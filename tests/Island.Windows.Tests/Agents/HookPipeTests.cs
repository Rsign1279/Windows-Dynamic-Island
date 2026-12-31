using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Island.Core.Agents;
using Island.Core.Ipc;
using Island.Core.Platform;
using Island.Core.Settings;
using Island.Tests;
using Island.Windows.Agents;

namespace Island.Windows.Tests.Agents;

public class HookPipeTests
{
    private sealed class Settings : ISettingsService
    {
        public IslandSettings Current { get; } = new();
        public event Action<IslandSettings, IslandSettings>? Changed { add { } remove { } }
        public void Update(Func<IslandSettings, IslandSettings> change) { }
    }

    private const string Request = """{"session_id":"s","hook_event_name":"PermissionRequest","tool_name":"Bash","tool_input":{"command":"ls"}}""";

    private static string NewName() => "island-test-" + Guid.NewGuid().ToString("N")[..12];

    [Fact]
    public void Belongs_to_the_user_and_denies_the_network()
    {
        using var pipe = HookPipe.Create(NewName(), first: true);
        var user = WindowsIdentity.GetCurrent().User!;
        var security = pipe.GetAccessControl();
        Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier)));
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        Assert.Equal(2, rules.Count);
        Assert.Contains(rules, r => r.AccessControlType == AccessControlType.Allow && r.IdentityReference == user);
        Assert.Contains(rules, r => r.AccessControlType == AccessControlType.Deny
            && ((SecurityIdentifier)r.IdentityReference).IsWellKnown(WellKnownSidType.NetworkSid));
    }

    [Fact]
    public async Task Does_not_start_on_a_name_that_is_taken()
    {
        var name = NewName();
        using var other = HookPipe.Create(name, first: true);
        await using var server = new HookServer(first => HookPipe.Create(name, first), (_, _) => Task.FromResult(HookVerdict.Allow), NullLog.Instance);
        Assert.False(server.Start());
    }

    [Theory]
    [InlineData(ApprovalDecision.Allow, "\"behavior\":\"allow\"")]
    [InlineData(ApprovalDecision.Deny, "\"behavior\":\"deny\"")]
    public async Task The_real_hook_gets_the_decision(ApprovalDecision decision, string expected)
    {
        var name = NewName();
        using var service = new AgentService(new Settings(), NullLog.Instance);
        await using var server = new HookServer(first => HookPipe.Create(name, first), service.HandleAsync, NullLog.Instance);
        Assert.True(server.Start());
        service.ApprovalRequested += r => service.Resolve(r.Id, decision);
        var result = await HookProcess.RunAsync(name, Request, "claude");
        Assert.Equal((0, ""), (result.ExitCode, result.Error));
        Assert.Contains(expected, result.Output);
        Assert.Equal(Environment.ProcessId, Assert.Single(service.Sessions).HostProcessId);
    }

    [Fact]
    public async Task The_real_hook_sends_nothing_to_a_pipe_of_another_owner()
    {
        var name = NewName();
        var security = new PipeSecurity();
        // The runner's account is an administrator, so it can give a pipe to that group.
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        Assert.True(new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(administrators), "This test needs an elevated account.");
        security.SetOwner(administrators);
        security.AddAccessRule(new(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        using var pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
        var hook = HookProcess.RunAsync(name, Request, "claude");
        await pipe.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(0, await pipe.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal((0, ""), ((await hook).ExitCode, (await hook).Output));
    }

    [Fact]
    public async Task Status_line_works_from_both_shells_and_keeps_the_previous_one()
    {
        var folder = Directory.CreateTempSubdirectory("island status ").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, ".claude"));
            var settings = Path.Combine(folder, ".claude", "settings.json");
            File.WriteAllText(settings, """{"statusLine":{"type":"command","command":"echo \"mine too\""}}""");
            var manager = new AgentIntegrationManager(new(folder, HookProcess.Exe, IsWindows: true, _ => null, IntegrationInstaller.ShortPath), NullLog.Instance);
            var installed = await manager.InstallAsync("claude-statusline");
            Assert.True(installed.Success, installed.Message);
            using var config = JsonDocument.Parse(File.ReadAllText(settings));
            var command = config.RootElement.GetProperty("statusLine").GetProperty("command").GetString()!;
            var gitBash = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe");
            foreach (var (shell, args) in new[] { ("powershell.exe", new[] { "-NoProfile", "-Command", command }), (gitBash, ["-c", command]) })
            {
                var result = await HookProcess.RunProgramAsync(shell, "nobody", """{"session_id":"s"}""", args);
                Assert.Equal((0, "mine too"), (result.ExitCode, result.Output.Trim()));
            }
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>The command lines that the installer writes, run by the shells that the agents use.</summary>
    [Theory]
    [InlineData("codex", "cmd.exe", "island it's & co ")]
    [InlineData("codex", "powershell.exe", "island it's & co ")]
    [InlineData("codex", "cmd.exe", "island plus space ")]
    [InlineData("codex", "powershell.exe", "island plus space ")]
    [InlineData("codex", "cmd.exe", "island-")]
    [InlineData("codex", "powershell.exe", "island-")]
    [InlineData("gemini", "powershell.exe", "island it's & co ")]
    public async Task Installed_commands_work_in_their_shell(string id, string program, string prefix)
    {
        var folder = Directory.CreateTempSubdirectory(prefix).FullName;
        try
        {
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(HookProcess.Exe)!)) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
            var exe = Path.Combine(folder, "island-hook.exe");
            Directory.CreateDirectory(Path.Combine(folder, "." + id));
            var manager = new AgentIntegrationManager(new(folder, exe, IsWindows: true, _ => null, IntegrationInstaller.ShortPath), NullLog.Instance);
            var installed = await manager.InstallAsync(id);
            Assert.True(installed.Success, installed.Message);
            using var config = JsonDocument.Parse(File.ReadAllText((await manager.ListAsync()).Single(i => i.Id == id).ConfigPath));
            var command = config.RootElement.GetProperty("hooks").GetProperty("SessionStart")[0].GetProperty("hooks")[0].GetProperty("command").GetString()!;

            var name = NewName();
            var received = new TaskCompletionSource<HookMessage>();
            await using var server = new HookServer(first => HookPipe.Create(name, first),
                (m, _) => { received.TrySetResult(m); return Task.FromResult(HookVerdict.Defer); }, NullLog.Instance);
            Assert.True(server.Start());

            // As build_command in Codex 0.180.0 (codex-rs/hooks/src/engine/command_runner.rs) does it. cmd.exe parses its
            // command line itself, so it must not get the escaping of an argument list.
            var start = program == "cmd.exe" ? new ProcessStartInfo(program) { Arguments = $"/c \"{command}\"" }
                : new ProcessStartInfo(program, ["-NoProfile", "-Command", id == "gemini" ? command
                    : command + "\nif ($?) { exit 0 }\nif ($LASTEXITCODE) { exit $LASTEXITCODE }\nexit 1"]);
            start.CreateNoWindow = true;
            (start.RedirectStandardInput, start.RedirectStandardOutput, start.RedirectStandardError) = (true, true, true);
            start.Environment["ISLAND_PIPE"] = name;
            using var shell = Process.Start(start)!;
            await shell.StandardInput.WriteAsync("""{"session_id":"shell","hook_event_name":"x","tool_name":"Bash"}""");
            shell.StandardInput.Close();
            var error = await shell.StandardError.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(60));
            await shell.WaitForExitAsync();
            Assert.True((shell.ExitCode, error) == (0, ""), $"{command}\nexit code {shell.ExitCode}\n{error}");
            Assert.Equal(id, (await received.Task.WaitAsync(TimeSpan.FromSeconds(10))).Provider);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
