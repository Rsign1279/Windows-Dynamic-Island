namespace Island.Core.Ipc;

/// <summary>
/// The shell Claude Code uses for status lines: Git Bash where present, otherwise PowerShell. Always a full path: for a
/// bare name Windows looks in the current folder before the system folders, and that is the project the agent has open.
/// </summary>
internal static class StatusLineShell
{
    /// <summary>Null when the shell is not where it belongs.</summary>
    public static (string Program, string[] Arguments)? Find(bool windows, Func<string, string?> variable,
        Func<Environment.SpecialFolder, string> folder, Func<string, bool> exists)
    {
        if (!windows) return ("/bin/sh", ["-c"]);
        var bash = variable("MSYSTEM") is { Length: > 0 };
        IEnumerable<string?> candidates = !bash
            ? [Path.Combine(folder(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe")]
            :
            [
                variable("CLAUDE_CODE_GIT_BASH_PATH"),
                Path.Combine(folder(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe"),
                Path.Combine(folder(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "bin", "bash.exe"),
                .. (variable("PATH") ?? "").Split(Path.PathSeparator).Select(p => Path.Combine(p, "bash.exe")),
            ];
        return candidates.FirstOrDefault(p => p is not null && Path.IsPathFullyQualified(p) && exists(p)) is { } program
            ? (program, bash ? ["-c"] : ["-NoProfile", "-Command"]) : null;
    }
}
