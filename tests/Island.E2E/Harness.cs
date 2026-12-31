using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;

namespace Island.E2E;

/// <summary>Thrown when an expectation is not met.</summary>
internal sealed class Failure(string message) : Exception(message);

/// <summary>Runs scenarios against one app instance, and records results, timings and screenshots.</summary>
internal sealed class Harness(string appDir, string outDir) : IDisposable
{
    private readonly List<(string Name, bool Ok, double Seconds, string Note)> _results = [];
    private readonly StringBuilder _measurements = new();
    private Process? _app;

    /// <summary>Writes down every window that comes to the front, because one that is not ours changes what a scenario sees.</summary>
    public void WatchForeground() => new Thread(() =>
    {
        var last = "";
        while (true)
        {
            var now = Desktop.Foreground();
            if (now != last) try { File.AppendAllText(Path.Combine(outDir, "foreground.log"), $"{DateTime.Now:HH:mm:ss.fff} {_running}: {last = now}{Environment.NewLine}"); } catch (IOException) { }
            Thread.Sleep(15);
        }
    }) { IsBackground = true }.Start();
    private string _running = "";

    public string AppDir => appDir;
    public string OutDir => outDir;
    public string DataDir { get; } = Path.Combine(Path.GetTempPath(), "island-e2e-" + Environment.ProcessId);
    public nint Island { get; private set; }
    public Process App => _app ?? throw new Failure("app is not running");
    public bool IsRunning => _app is { HasExited: false };
    public string Note { get; set; } = "";
    public string HookExe => Path.Combine(appDir, "island-hook.exe");

    public void Launch() => Launch(visible: true);
    public void Launch(bool visible)
    {
        var sw = Stopwatch.StartNew();
        _app = NormalUser.Start(Path.Combine(appDir, "Island.exe"), new Dictionary<string, string>
        {
            ["ISLAND_DATA_DIR"] = DataDir,
            // Never the user's own Claude Code settings.
            ["CLAUDE_CONFIG_DIR"] = Path.Combine(DataDir, "claude-config"),
            ["PATH"] = (RealClaude.Bin is { } bin ? bin + ";" : "") + Environment.GetEnvironmentVariable("PATH"),
        });
        if (!Desktop.WaitFor(() => (Island = Desktop.FindWindow(null, "ISLAND")) != 0 && (!visible || Desktop.IsWindowVisible(Island) && Desktop.RegionOf(Island).W > 10), 20))
            throw new Failure($"no island window; exited={_app.HasExited}");
        Measure("startup_ms", sw.ElapsedMilliseconds);
        Note = $"integrity 0x{NormalUser.Integrity(_app):X}, Explorer {string.Join(", ", Process.GetProcessesByName("explorer").Select(p => $"0x{NormalUser.Integrity(p):X}"))}";
    }

    /// <summary>A runner shows dialogs, prompts and leftovers of a failed scenario at any time. On a real PC nothing is closed.</summary>
    private void ClearDesktop()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is null) return;
        if (Desktop.ClassOf(Desktop.GetForegroundWindow()) is "Windows.UI.Core.CoreWindow") Desktop.Press(0x1B); // Start or search
        // The runner's image starts wsl.exe while it is still being set up. Its window asks to install WSL and takes the keyboard.
        foreach (var p in Process.GetProcessesByName("wsl")) { try { p.Kill(); } catch (Exception) { /* it just ended */ } }
        var closed = false;
        foreach (var w in Desktop.OtherWindows(_app?.Id)) 
        {
            // The runner itself lives in a terminal, so those are only put away.
            if (Desktop.ClassOf(w) is "CASCADIA_HOSTING_WINDOW_CLASS" or "ConsoleWindowClass") Desktop.Minimize(w); else Desktop.CloseWindow(w);
            closed = true;
        }
        if (closed) Thread.Sleep(400);
    }

    public void Measure(string name, double value) { _measurements.AppendLine($"{name}={value:0.##}"); Console.WriteLine($"   {name}={value:0.##}"); }

    public void Run(string name, Action scenario)
    {
        ClearDesktop();
        _running = name;
        var sw = Stopwatch.StartNew();
        Note = "";
        try
        {
            // Scenarios can be run one by one, so none may rely on an earlier one having left the app running.
            if (_app is null && _results.Count > 0) { Launch(); Thread.Sleep(2000); }
            scenario();
            if (_app is { HasExited: true }) throw new Failure($"the app exited with 0x{_app.ExitCode:X8}");
            _results.Add((name, true, sw.Elapsed.TotalSeconds, Note));
        }
        catch (Exception e)
        {
            _results.Add((name, false, sw.Elapsed.TotalSeconds, e is Failure ? e.Message : e.ToString()));
            try
            {
                var file = "FAIL-" + string.Concat(name.Where(c => c is ' ' || char.IsAsciiLetterOrDigit(c))).Replace(' ', '-'); // a colon would hide it in a stream
                Shot(file, full: true);
                File.WriteAllLines(Path.Combine(outDir, file + ".txt"), [$"In front: {Desktop.Foreground()}", .. Desktop.Texts(Island)]);
                if (Region.H > 60) { Desktop.Press(0x1B); Thread.Sleep(300); Desktop.Press(0x1B); } // no panel may be left for the next scenario
            }
            catch (Exception) { /* the evidence is a bonus */ }
        }
        var r = _results[^1];
        Console.WriteLine($"{(r.Ok ? "PASS" : "FAIL")} {name} ({r.Seconds:0.0}s) {r.Note}");
        File.WriteAllLines(Path.Combine(outDir, "results.md"),
            ["| Scenario | Result | Seconds | Note |", "|---|---|---|---|", .. _results.Select(x => $"| {x.Name} | {(x.Ok ? "pass" : "**FAIL**")} | {x.Seconds:0.0} | {x.Note.ReplaceLineEndings(" ").Replace("|", "\\|")} |")]);
        File.WriteAllText(Path.Combine(outDir, "measurements.txt"), _measurements.ToString());
    }

    public bool AllPassed => _results.Count > 0 && _results.All(r => r.Ok);

    public static void Check(bool ok, string message) { if (!ok) throw new Failure(message); }
    public static void Eventually(Func<bool> condition, string message, double seconds = 5) => Check(Desktop.WaitFor(condition, seconds), message);

    public Desktop.RECT Region => Desktop.RegionOf(Island);

    /// <summary>Waits until the island has stopped changing size.</summary>
    public void Settle()
    {
        var last = Region; var stable = 0;
        // Longer than a panel takes to close, because its region keeps the old size until the motion is over.
        Desktop.WaitFor(() => { var r = Region; stable = r.Equals(last) ? stable + 1 : 0; last = r; return stable >= 13; }, 6);
    }

    /// <summary>Saves the part of the desktop around the island.</summary>
    public void Shot(string name, bool full = false)
    {
        using var bmp = full ? Desktop.Capture(0, 0, Desktop.ScreenWidth, Desktop.ScreenHeight)
            : Desktop.Capture(Math.Max(0, Desktop.ScreenWidth / 2 - 330), 0, Math.Min(660, Desktop.ScreenWidth), Math.Min(560, Desktop.ScreenHeight));
        bmp.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
    }

    /// <summary>Records what is on screen as numbered frames while an action runs.</summary>
    public void Record(string name, double seconds, Action action)
    {
        var dir = Directory.CreateDirectory(Path.Combine(outDir, "rec-" + name)).FullName;
        var frames = new List<(long Ms, Bitmap Bmp)>();
        var clock = Stopwatch.StartNew();
        var worker = Task.Run(async () => { await Task.Delay(150); action(); });
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            var t = clock.ElapsedMilliseconds;
            frames.Add((t, Desktop.Capture(Math.Max(0, Desktop.ScreenWidth / 2 - 260), 0, 520, 340)));
            var wait = 33 - (clock.ElapsedMilliseconds - t);
            if (wait > 0) Thread.Sleep((int)wait);
        }
        worker.GetAwaiter().GetResult();
        foreach (var (ms, bmp) in frames) { bmp.Save(Path.Combine(dir, $"{ms:00000}.png"), ImageFormat.Png); bmp.Dispose(); }
    }

    /// <summary>A second start of the program, which only talks to the running one.</summary>
    public Process Start(string arguments = "")
    {
        var info = new ProcessStartInfo(Path.Combine(appDir, "Island.exe"), arguments) { UseShellExecute = false };
        info.Environment["ISLAND_DATA_DIR"] = DataDir;
        return Process.Start(info)!;
    }

    /// <summary>After the app has replaced itself: checks that the old process ended by itself and follows the new one.</summary>
    public void Adopt()
    {
        var old = App;
        Check(old.WaitForExit(5000) && old.ExitCode == 0, "the old instance did not quit cleanly");
        Check(Desktop.WaitFor(() => (_app = Process.GetProcessesByName("Island").FirstOrDefault(p => p.Id != old.Id)) is not null, 10), "no new instance");
        _ = App.SafeHandle; // keeps the exit code readable
        Check(Desktop.WaitFor(() => (Island = Desktop.FindWindow(null, "ISLAND")) != 0 && Desktop.RegionOf(Island).W > 10, 10), "the new instance shows no island");
    }

    public int Quit()
    {
        using var p = Start("--quit");
        p.WaitForExit(15000);
        if (!App.WaitForExit(5000)) return -1;
        var code = App.ExitCode;
        _app = null; // leaving was intended
        return code;
    }

    public (int Exit, string Output, TimeSpan Took) Hook(string arguments, string stdin, int timeoutMs = 60000)
    {
        var info = new ProcessStartInfo(HookExe, arguments) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true };
        info.Environment["ISLAND_DATA_DIR"] = DataDir;
        var sw = Stopwatch.StartNew();
        using var p = Process.Start(info)!;
        p.StandardInput.Write(stdin);
        p.StandardInput.Close();
        var output = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { p.Kill(); throw new Failure("hook relay did not exit"); }
        return (p.ExitCode, output.Result, sw.Elapsed);
    }

    public void Dispose()
    {
        try
        {
            if (_app is { HasExited: false }) _app.Kill();
            foreach (var f in Directory.Exists(Path.Combine(DataDir, "logs")) ? Directory.GetFiles(Path.Combine(DataDir, "logs")) : [])
                File.Copy(f, Path.Combine(outDir, Path.GetFileName(f)), true);
            Directory.Delete(DataDir, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
