using System.Buffers.Text;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Island.Core.Ipc;

namespace Island.Hook;

/// <summary>
/// Claude Code's status line command. Passes the session's usage limits to Island, then shows the status line the user had
/// before, or a short one of its own. "--previous" holds the user's original "statusLine" setting as base64url JSON:
/// quoting a command inside another is not possible in a way that both Git Bash and PowerShell accept.
/// </summary>
internal static class StatusLine
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(20);

    public static void Run(string[] args)
    {
        var started = DateTimeOffset.UtcNow;
        if (Relay.ReadInput() is not { } input) return;
        var previous = args is ["--previous", var encoded] ? PreviousCommand(encoded) : null;
        var command = previous is null ? null : Task.Run(() => RunPrevious(previous, input));
        try
        {
            using var doc = JsonDocument.Parse(input);
            if (command is null) Print(Describe(doc.RootElement));
            using var pipe = Relay.Connect();
            if (pipe is not null) Relay.Send(pipe, "claude", HookKind.StatusLine, started, doc.RootElement);
        }
        catch (Exception e) when (e is JsonException or IOException or OperationCanceledException or InvalidOperationException) { }
        command?.Wait();
    }

    private static string? PreviousCommand(string encoded)
    {
        try
        {
            using var doc = JsonDocument.Parse(Base64Url.DecodeFromChars(encoded));
            return doc.RootElement.TryGetProperty("command", out var c) ? c.GetString() : null;
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException) { return null; }
    }

    private static void RunPrevious(string command, byte[] input)
    {
        var start = new ProcessStartInfo { RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
        // The same shell Claude Code uses for status lines: Git Bash where present, otherwise PowerShell.
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("MSYSTEM") is { Length: > 0 })
        {
            start.FileName = OperatingSystem.IsWindows() ? GitBash() : "/bin/sh";
            start.ArgumentList.Add("-c");
        }
        else
        {
            start.FileName = "powershell.exe";
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-Command");
        }
        start.ArgumentList.Add(command);
        using var process = Process.Start(start)!;
        try
        {
            using var stdin = process.StandardInput.BaseStream;
            stdin.Write(input);
        }
        catch (IOException) { } // The command does not read its input.
        if (!process.WaitForExit(CommandTimeout)) process.Kill(entireProcessTree: true);
    }

    private static string GitBash()
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new[]
        {
            Environment.GetEnvironmentVariable("CLAUDE_CODE_GIT_BASH_PATH"),
            Path.Combine(programs, "Git", "bin", "bash.exe"),
            Path.Combine(local, "Programs", "Git", "bin", "bash.exe"),
        }.FirstOrDefault(File.Exists) ?? "bash.exe";
    }

    /// <summary>For example "Opus · my-project · 5h 23% · 7d 41%".</summary>
    private static string Describe(JsonElement root)
    {
        List<string> parts = [];
        if (Find(root, "model", "display_name") is { ValueKind: JsonValueKind.String } model) parts.Add(model.GetString()!);
        if (Find(root, "cwd") is { ValueKind: JsonValueKind.String } cwd && cwd.GetString()!.TrimEnd('/', '\\').Split('/', '\\')[^1] is { Length: > 0 } folder)
            parts.Add(folder);
        foreach (var (window, label) in new[] { ("five_hour", "5h"), ("seven_day", "7d") })
            if (Find(root, "rate_limits", window, "used_percentage") is { ValueKind: JsonValueKind.Number } used)
                parts.Add($"{label} {used.GetDouble():0}%");
        return string.Concat(string.Join(" · ", parts).Where(c => !char.IsControl(c)));
    }

    private static JsonElement? Find(JsonElement e, params ReadOnlySpan<string> path)
    {
        foreach (var name in path)
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out e)) return null;
        return e;
    }

    private static void Print(string line)
    {
        using var stdout = Console.OpenStandardOutput();
        stdout.Write(Encoding.UTF8.GetBytes(line));
    }
}
