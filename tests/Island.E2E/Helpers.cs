using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows.Forms;

namespace Island.E2E;

/// <summary>The separate process that publishes a genuine Windows media session.</summary>
internal sealed class TestPlayer : IDisposable
{
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _lines = new();
    private TestPlayer(Process p)
    {
        _process = p;
        p.OutputDataReceived += (_, e) => { if (e.Data is { } line) _lines.Enqueue(line); };
        p.BeginOutputReadLine();
    }

    public static TestPlayer? Start(int tracks)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Island.slnx"))) root = root.Parent;
        var exe = root is null ? null : Directory.EnumerateFiles(Path.Combine(root.FullName, "tests", "Island.TestMediaPlayer", "bin"), "Island.TestMediaPlayer.exe", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        if (exe is null) return null;
        return new(Process.Start(new ProcessStartInfo(exe, $"--tracks {tracks}") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!);
    }

    public void Send(string command) { if (!_process.HasExited) { _process.StandardInput.WriteLine(command); _process.StandardInput.Flush(); } }
    public bool Saw(string line) => _lines.Contains(line);
    public int CurrentTrack => int.Parse(_lines.Last(l => l.StartsWith("TRACK "))[6..]);
    public void Dispose() { try { _process.Kill(); } catch (InvalidOperationException) { } _process.Dispose(); }
}

/// <summary>A borderless window covering the primary monitor, like a game or a video.</summary>
internal sealed class FullscreenWindow : IDisposable
{
    private readonly Form _form = new() { FormBorderStyle = FormBorderStyle.None, BackColor = System.Drawing.Color.DarkSlateGray, ShowInTaskbar = true, TopMost = true, StartPosition = FormStartPosition.Manual };
    private readonly Thread _thread;

    private FullscreenWindow()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _form.Bounds = Screen.PrimaryScreen!.Bounds;
            _form.Shown += (_, _) => { _form.Activate(); ready.Set(); };
            Application.Run(_form);
        });
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait(5000);
        Desktop.Click(Desktop.ScreenWidth / 2, Desktop.ScreenHeight / 2); // a real click makes it the foreground window
    }

    public static FullscreenWindow Show() => new();
    public string Describe()
    {
        var front = Desktop.GetForegroundWindow();
        return $"{(string)_form.Invoke(() => $"window {_form.Bounds}, visible {_form.Visible}, in front {_form.Handle == front}")}; in front {Desktop.ClassOf(front)}; screen {Desktop.ScreenWidth}x{Desktop.ScreenHeight}";
    }
    public void Dispose() { if (_thread.IsAlive) { _form.BeginInvoke(_form.Close); _thread.Join(3000); } }
}
