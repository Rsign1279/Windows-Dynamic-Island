using System.Diagnostics;

namespace Island.E2E;

/// <summary>Microsoft Edge playing a page of ours, through the media session that Edge itself publishes.</summary>
internal sealed class EdgePlayer : IDisposable
{
    private readonly Process _process;
    private readonly string _profile;

    private EdgePlayer(Process process, string profile) => (_process, _profile) = (process, profile);

    public static EdgePlayer? Start(string folder)
    {
        var exe = new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), "Microsoft", "Edge", "Application", "msedge.exe")).FirstOrDefault(File.Exists);
        if (exe is null) return null;
        Directory.CreateDirectory(folder);
        WriteTone(Path.Combine(folder, "tone.wav"), seconds: 60);
        var page = Path.Combine(folder, "page.html");
        File.WriteAllText(page, """
            <!doctype html><title>starting</title><body style="background:#223">
            <audio id=a src=tone.wav loop autoplay></audio>
            <script>
              const c = document.createElement('canvas'); c.width = c.height = 256;
              const g = c.getContext('2d'); g.fillStyle = '#e08a2e'; g.fillRect(0, 0, 256, 256); g.fillStyle = '#7a1f4b'; g.arc(128, 128, 80, 0, 7); g.fill();
              navigator.mediaSession.metadata = new MediaMetadata({ title: 'Played by Edge', artist: 'A real browser', artwork: [{ src: c.toDataURL(), sizes: '256x256', type: 'image/png' }] });
              a.onplay = () => document.title = 'island-playing'; a.onpause = () => document.title = 'island-paused';
            </script>
            """);
        var profile = Path.Combine(folder, "profile");
        string[] arguments = [$"--user-data-dir={profile}", "--no-first-run", "--no-default-browser-check", "--autoplay-policy=no-user-gesture-required",
            "--window-size=700,400", "--window-position=20,320", $"--app={new Uri(page)}"];
        return new(Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false })!, profile);
    }

    /// <summary>The page reports what its player does in the window title.</summary>
    public string Title { get { _process.Refresh(); return _process.HasExited ? "" : _process.MainWindowTitle; } }

    private static void WriteTone(string path, int seconds)
    {
        const int rate = 8000;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + rate * seconds * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(rate * seconds * 2);
        for (var i = 0; i < rate * seconds; i++) w.Write((short)(3000 * Math.Sin(i * 2 * Math.PI * 440 / rate)));
    }

    public void Dispose()
    {
        try { _process.Kill(entireProcessTree: true); _process.WaitForExit(5000); } catch (InvalidOperationException) { }
        _process.Dispose();
    }
}

/// <summary>
/// The published Claude Code program. Only the model is scripted (tests/e2e/mock-anthropic.mjs); hooks, permissions and the
/// command it runs are its own. CLAUDE_CODE_BIN names the folder with claude.exe or claude.cmd.
/// </summary>
internal sealed class RealClaude : IDisposable
{
    private const int Port = 8977;
    private readonly Process _model;
    private readonly string _config;
    private Process? _running;
    public static string? Bin => Environment.GetEnvironmentVariable("CLAUDE_CODE_BIN") is { Length: > 0 } bin ? bin : null;

    public RealClaude(string config)
    {
        _config = config;
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Island.slnx"))) root = root.Parent;
        _model = Process.Start(new ProcessStartInfo("node", [Path.Combine(root.FullName, "tests", "e2e", "mock-anthropic.mjs"), Port.ToString(), "echo hi > made.txt"])
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        _model.OutputDataReceived += (_, _) => { }; _model.BeginOutputReadLine();
    }

    public Task<(int Exit, string Output)> Run(string project, string log) => Task.Run(() =>
    {
        Directory.CreateDirectory(project);
        // cmd.exe finds claude.exe as well as npm's claude.cmd.
        var info = new ProcessStartInfo("cmd.exe") { Arguments = $"/d /c claude -p \"Please run it\" --permission-mode default --output-format json --debug-file \"{log}\"", WorkingDirectory = project,
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        info.Environment["PATH"] = Bin + ";" + Environment.GetEnvironmentVariable("PATH");
        foreach (var (k, v) in new Dictionary<string, string> { ["CLAUDE_CONFIG_DIR"] = _config, ["ANTHROPIC_BASE_URL"] = $"http://127.0.0.1:{Port}",
            ["ANTHROPIC_API_KEY"] = "dummy", ["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1" }) info.Environment[k] = v;
        using var p = Process.Start(info)!;
        _running = p;
        p.StandardInput.Close();
        var error = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(150_000)) { p.Kill(entireProcessTree: true); throw new Failure("Claude Code did not finish"); }
        return (p.ExitCode, output.Result + error.Result);
    });

    /// <summary>Ends a run that a failed scenario left behind; its request would appear in the middle of the next one.</summary>
    public void Abort() { try { _running?.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* finished */ } }

    public void Dispose() { try { _model.Kill(); } catch (InvalidOperationException) { } _model.Dispose(); }
}
