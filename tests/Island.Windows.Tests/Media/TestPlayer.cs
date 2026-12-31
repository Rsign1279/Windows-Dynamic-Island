using System.Collections.Concurrent;
using System.Diagnostics;

namespace Island.Windows.Tests.Media;

/// <summary>Runs tests/Island.TestMediaPlayer: a separate process with a genuine Windows media session.</summary>
internal sealed class TestPlayer : IDisposable
{
    public const string AppId = "Island.TestMediaPlayer";
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _lines = new();

    public TestPlayer(string arguments = "")
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Island.TestMediaPlayer.exe");
        _process = Process.Start(new ProcessStartInfo(path, arguments + " --exit-after 2000")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true,
        })!;
        _process.OutputDataReceived += (_, e) => { if (e.Data is { } line) _lines.Enqueue(line); };
        _process.ErrorDataReceived += (_, e) => { if (e.Data is { } line) _lines.Enqueue("error: " + line); };
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    public string Output => string.Join('\n', _lines);
    public bool Has(string line) => _lines.Contains(line);
    public void Send(string command) => _process.StandardInput.WriteLine(command);
    public void Kill() { _process.Kill(); _process.WaitForExit(); }

    public void Dispose()
    {
        if (!_process.HasExited) Kill();
        _process.Dispose();
    }
}

internal static class Wait
{
    public static async Task UntilAsync(Func<bool> condition, Func<string> describe, double seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed.TotalSeconds < seconds, $"Timed out. {describe()}");
            await Task.Delay(20);
        }
    }
}
