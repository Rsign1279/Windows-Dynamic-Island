using Island.Core.Ipc;

namespace Island.Core.Tests.Agents;

public class StatusLineShellTests
{
    private static readonly string Root = OperatingSystem.IsWindows() ? @"C:\" : "/"; // "/x" is not a full path on Windows
    private static string Folder(Environment.SpecialFolder folder) => Root + folder;
    private static string? Find(bool gitBash, Func<string, bool> exists, string? configured = null, string path = "") =>
        StatusLineShell.Find(true, name => name switch { "MSYSTEM" => gitBash ? "MINGW64" : null, "CLAUDE_CODE_GIT_BASH_PATH" => configured, "PATH" => path, _ => null },
            Folder, exists)?.Program;

    [Fact]
    public void Powershell_comes_from_the_system_folder() =>
        Assert.Equal(Path.Combine(Root + "System", "WindowsPowerShell", "v1.0", "powershell.exe"), Find(false, _ => true));

    /// <summary>A relative name would be looked up in the project folder, which may hold a program planted there.</summary>
    [Theory]
    [InlineData("bash.exe", "")]
    [InlineData("./bash.exe", ".")]
    [InlineData(null, "tools")]
    public void Nothing_in_the_current_folder_is_run(string? configured, string path)
    {
        Assert.Null(Find(true, p => !Path.IsPathFullyQualified(p), configured, path));
        Assert.Null(Find(false, p => !Path.IsPathFullyQualified(p), configured, path));
    }

    [Fact]
    public void Git_bash_is_found_where_it_was_configured_or_on_the_path()
    {
        string git = Path.Combine(Root + "git", "bash.exe"), other = Path.Combine(Root + "other", "bash.exe");
        Assert.Equal(git, Find(true, p => p == git, configured: git));
        Assert.Equal(other, Find(true, p => p == other, path: "relative" + Path.PathSeparator + Root + "other"));
    }
}
