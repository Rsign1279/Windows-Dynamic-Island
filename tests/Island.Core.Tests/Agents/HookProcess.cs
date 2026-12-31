using System.Diagnostics;
using System.Reflection;

namespace Island.Tests;

/// <summary>Runs the real island-hook. ISLAND_HOOK_EXE selects another build, such as the published native one.</summary>
internal static class HookProcess
{
    public static string Exe { get; } = Environment.GetEnvironmentVariable("ISLAND_HOOK_EXE") is { Length: > 0 } exe ? exe
        : Path.GetFullPath(Path.Combine(
            typeof(HookProcess).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "HookFolder").Value!,
            OperatingSystem.IsWindows() ? "island-hook.exe" : "island-hook"));

    public sealed record Result(int ExitCode, string Output, string Error, TimeSpan Elapsed);

    public static Task<Result> RunAsync(string? pipe, string input, params string[] args) => RunProgramAsync(Exe, pipe, input, args);

    public static async Task<Result> RunProgramAsync(string program, string? pipe, string input, IEnumerable<string> args, CancellationToken kill = default)
    {
        var start = new ProcessStartInfo(program, args)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        if (pipe is not null) start.Environment["ISLAND_PIPE"] = pipe;
        var clock = Stopwatch.StartNew();
        using var process = Process.Start(start)!;
        await using var _ = kill.Register(process.Kill);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(input);
        process.StandardInput.Close();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        return new(process.ExitCode, await output, await error, clock.Elapsed);
    }
}
