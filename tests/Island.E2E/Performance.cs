using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static Island.E2E.Desktop;

namespace Island.E2E;

/// <summary>
/// Measurements for PERFORMANCE.md. Each scenario starts its own instance with fresh data and drives it by hotkeys and
/// mouse only: UI Automation makes the app build a second, accessible tree, which would count as its own memory.
/// </summary>
internal static partial class Performance
{
    private const ushort Escape = 0x1B, Home = 'I', Clipboard = 'V', Launcher = 0x20;
    private static Harness h = null!;
    private static readonly StringBuilder s_details = new();
    private static string? s_error;
    private static int MidX => ScreenWidth / 2;
    private static RECT Canvas => new() { L = MidX - 380, T = 0, R = MidX + 380, B = 620 };

    public static void Run(Harness harness, Action<string, Action> run)
    {
        h = harness;
        // The harness starts the app before a scenario. Only one instance can run, and a second one would exit at once.
        void scenario(string name, Action body) => run(name, () =>
        {
            if (h.IsRunning) h.Quit();
            s_error = null;
            body();
            if (s_error is not null) throw new Failure($"these numbers do not count, the app logged an error: {s_error}");
        });
        scenario("Performance: start", Start);
        scenario("Performance: memory", Memory);
        scenario("Performance: response", Response);
        scenario("Performance: UI thread", UiThread);
        scenario("Performance: idle", Idle);
    }

    // ---- scenarios ------------------------------------------------------------------------------------------------

    /// <summary>Cold: with an empty file cache, as after a reboot. Warm: again, right after.</summary>
    private static void Start()
    {
        var (cold, warm, painted) = (new List<double>(), new List<double>(), new List<double>());
        using var watch = new ScreenWatch(Canvas);
        for (var i = 0; i < 9; i++)
        {
            var isCold = i < 3;
            if (isCold && !ProcessProbe.DropFileCache()) throw new Failure("the file cache cannot be emptied: not an administrator");
            Thread.Sleep(1500);
            using var s = new Session();
            (isCold ? cold : warm).Add(s.VisibleMs);
            Thread.Sleep(1200);
            if (watch.Since(s.StartedAt) is [var first, ..]) painted.Add(Ms(s.StartedAt, first.At));
            Detail($"start {(isCold ? "cold" : "warm")}: window visible {s.VisibleMs:0} ms, first change on screen {(painted.Count > i ? painted[^1] : double.NaN):0} ms");
        }
        Report("start_cold_ms", cold);
        Report("start_warm_ms", warm);
        Report("start_cold_painted_ms", painted.Take(3));
        Report("start_warm_painted_ms", painted.Skip(3));
    }

    private static void Memory()
    {
        using var s = new Session();
        Thread.Sleep(5000);
        s.Memory("after_start");
        Thread.Sleep(45000);
        s.Memory("after_45s_idle");
        UseEveryPanel(s);
        Thread.Sleep(4000);
        s.Memory("after_every_panel");
        using var watch = new ScreenWatch(Canvas);
        Thread.Sleep(60000);
        s.Memory("60s_later");
        // The cost of whatever was released meanwhile.
        foreach (var (name, key) in ((string, ushort)[])[("home", Home), ("clipboard", Clipboard), ("launcher", Launcher)])
        {
            var open = Act(s, watch, () => Press(0x11, 0x12, key));
            if (double.IsNaN(open.Pixel)) throw new Failure($"{name} showed nothing: the app no longer draws");
            Report($"after_idle_{name}_ms", [open.Pixel]);
            Close(s, watch);
        }
        for (var i = 0; i < 60; i++) { Press(0x11, 0x12, i % 2 == 0 ? Clipboard : Launcher); Thread.Sleep(220); Press(Escape); Thread.Sleep(180); }
        Thread.Sleep(4000);
        s.Memory("after_60_quick_panels");
        // What a screen reader, or a test that uses UI Automation, adds.
        for (var i = 0; i < 9; i++)
        {
            Press(0x11, 0x12, i % 3 == 0 ? Home : i % 3 == 1 ? Clipboard : Launcher); Thread.Sleep(900);
            _ = Texts(s.Window).Count();
            Close(s, null);
        }
        s.Memory("after_ui_automation");
        Thread.Sleep(60000);
        s.Memory("60s_after_ui_automation");
        if (double.IsNaN(Act(s, watch, () => Press(0x11, 0x12, Home)).Pixel)) throw new Failure("the app no longer draws");
    }

    /// <summary>From the injected input to the first presented change, and the presented frames that follow.</summary>
    private static void Response()
    {
        const int sessions = 2, repeats = 4;
        var pixel = new SortedDictionary<string, List<double>>();
        var region = new SortedDictionary<string, List<double>>();
        var frames = new SortedDictionary<string, List<double>>();
        void Add(string name, Reaction r)
        {
            foreach (var (to, value) in ((SortedDictionary<string, List<double>>, double)[])[(pixel, r.Pixel), (region, r.Region)])
            {
                if (!to.TryGetValue(name, out var list)) to[name] = list = [];
                if (double.IsFinite(value)) list.Add(value);
            }
            if (!frames.TryGetValue(name, out var all)) frames[name] = all = [];
            all.AddRange(r.Intervals);
            Detail($"{name}: first change {r.Pixel:0.0} ms, window region {r.Region:0.0} ms, {r.Intervals.Count} intervals, longest {(r.Intervals.Count == 0 ? 0 : r.Intervals.Max()):0.0} ms; {r.Last}");
        }

        using var watch = new ScreenWatch(Canvas);
        for (var n = 0; n < sessions; n++)
        {
            using var s = new Session();
            Thread.Sleep(3000);
            if (s.Region.H > 24) throw new Failure("the island is not dormant");
            if (n == 0)
            {
                // Control: does moving the mouse alone count as a change?
                var before = Stopwatch.GetTimestamp();
                Glide(MidX - 200, 400, MidX + 200, 450);
                Thread.Sleep(300);
                h.Measure("perf_control_changes_by_mouse_alone", watch.Since(before).Count);
                Away(s, watch);
            }
            for (var i = 0; i <= repeats; i++)
            {
                var when = i == 0 ? "first" : "again";
                Add($"hover {when}", Act(s, watch, () => Move(MidX, s.Region.T + 5)));
                Add($"click open home {when}", Act(s, watch, () => { Down(); Up(); }));
                Add("close home", Act(s, watch, () => Press(Escape)));
                Away(s, watch);
                Add($"hotkey home {when}", Act(s, watch, () => Press(0x11, 0x12, Home)));
                Close(s, watch);
                Add($"hotkey clipboard {when}", Act(s, watch, () => Press(0x11, 0x12, Clipboard)));
                Close(s, watch);
                Add($"hotkey launcher {when}", Act(s, watch, () => Press(0x11, 0x12, Launcher)));
                Add("close launcher", Act(s, watch, () => Press(Escape)));
                Close(s, watch);
                Press(0x11, 0x12, Home); s.Settle(); PointAtHomeSettings(s); // first, so that the highlight under the pointer does not count
                Add($"click open settings {when}", Act(s, watch, () => { Down(); Up(); }));
                if (s.Region.H < 250) { h.Shot($"FAIL-settings-{n}-{i}", full: true); throw new Failure("settings did not open"); }
                Close(s, watch);
                Away(s, watch);
            }
        }
        foreach (var (name, values) in pixel) Report($"response_{Key(name)}_ms", values);
        foreach (var (name, values) in region) Report($"region_{Key(name)}_ms", values);
        foreach (var (name, values) in frames) Report($"frames_{Key(name)}_ms", values);
        Report("frames_all_ms", frames.Values.SelectMany(v => v));
    }

    /// <summary>The app's own frame log during the same transitions: how evenly the UI thread was called, not what was shown.</summary>
    private static void UiThread()
    {
        using var s = new Session(log: true);
        Thread.Sleep(2500);
        for (var i = 0; i < 6; i++)
            foreach (var key in (ushort[])[Home, Clipboard, Launcher])
            {
                Press(0x11, 0x12, key); Thread.Sleep(1100);
                Press(Escape); Thread.Sleep(1100);
            }
        var log = Path.Combine(s.Data, "logs", "island.log");
        using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        File.WriteAllText(Path.Combine(h.OutDir, "performance-island.log"), text);
        var groups = FrameLine().Matches(text).GroupBy(m => m.Groups[1].Value.Replace('/', '_').ToLowerInvariant());
        static double Number(Match m, int group) => double.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);
        foreach (var g in groups)
        {
            h.Measure($"perf_uithread_{g.Key}_mean_ms", g.Average(m => Number(m, 2)));
            h.Measure($"perf_uithread_{g.Key}_p95_median_ms", Median(g.Select(m => Number(m, 3))));
            h.Measure($"perf_uithread_{g.Key}_max_ms", g.Max(m => Number(m, 4)));
        }
    }

    [GeneratedRegex(@"frames: (\S+): .*?MeanMs = ([\d.]+), P95Ms = ([\d.]+), MaxMs = ([\d.]+)")] private static partial Regex FrameLine();

    /// <summary>CPU time and thread wakeups, of the app and of the compositor that draws for it.</summary>
    private static void Idle()
    {
        Sample("without_island", null, 20);
        using var s = new Session();
        Thread.Sleep(15000); // past the work after a start
        if (s.Region.H > 24) throw new Failure("the island is not dormant");
        Sample("dormant", s, 30);
        Press(0x11, 0x12, Home); s.Settle(); Thread.Sleep(2000);
        Sample("home_open", s, 20);
        using (var watch = new ScreenWatch(Canvas))
        {
            var from = Stopwatch.GetTimestamp();
            Thread.Sleep(3000);
            var frames = watch.Since(from);
            h.Measure("perf_home_open_at_rest_screen_updates_per_s", frames.Count / 3.0);
            foreach (var g in frames.GroupBy(f => f.Dirty).OrderByDescending(g => g.Count()).Take(5)) Detail($"home at rest: {g.Count()} updates of {Show(g.Key)}, island {Show(s.Region)}");
        }
        Close(s, null);
        using var player = TestPlayer.Start(tracks: 5) ?? throw new Failure("the test player is not built");
        if (!WaitFor(() => s.Region.H is > 28 and < 60, 15)) throw new Failure("no music pill");
        Thread.Sleep(5000);
        Sample("music_playing", s, 30);
        Press(0x11, 0x12, Home); s.Settle(); Thread.Sleep(2000);
        if (s.Region.H < 120) throw new Failure("the player did not open");
        Sample("music_playing_open", s, 20);
        Press(Escape); s.Settle();
        player.Send("pause");
        Thread.Sleep(2000);
        h.Note = $"paused: island {s.Region.W}x{s.Region.H}";
        Sample("music_paused", s, 30);
    }

    private static void Sample(string state, Session? s, int seconds)
    {
        var island = s is null ? null : ProcessProbe.Read("Island.exe", s.App.Id);
        var dwm = ProcessProbe.Read("dwm.exe");
        Thread.Sleep(seconds * 1000);
        h.Measure($"perf_dwm_{state}_cpu_percent_of_one_core", ProcessProbe.Read("dwm.exe").CpuPercent(dwm));
        if (island is null) return;
        var now = ProcessProbe.Read("Island.exe", s!.App.Id);
        h.Measure($"perf_{state}_cpu_percent_of_one_core", now.CpuPercent(island));
        h.Measure($"perf_{state}_cpu_percent_of_machine", now.CpuPercent(island) / Environment.ProcessorCount);
        h.Measure($"perf_{state}_context_switches_per_s", now.SwitchesPerSecond(island));
        Detail($"{state}: switches by thread over {now.Seconds(island):0} s: " + string.Join(", ",
            now.Busiest(island).Take(8).Where(t => t.Switches > 0).Select(t => $"{(ProcessProbe.NameOf(t) is { Length: > 0 } name ? name : t.Id)}={t.Switches}")));
    }

    // ---- driving --------------------------------------------------------------------------------------------------

    /// <summary>One app instance with its own empty data folder.</summary>
    private sealed class Session : IDisposable
    {
        public Session(bool log = false)
        {
            Data = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"island-perf-{Environment.ProcessId}-{s_count++}")).FullName;
            if (log) File.WriteAllText(Path.Combine(Data, "settings.json"), """{ "diagnosticLogging": true }""");
            Move(40, ScreenHeight - 120);
            if (FindWindow(null, "ISLAND") != 0) throw new Failure("another instance is running");
            StartedAt = Stopwatch.GetTimestamp();
            App = NormalUser.Start(Path.Combine(h.AppDir, "Island.exe"), new Dictionary<string, string>
            {
                ["ISLAND_DATA_DIR"] = Data,
                ["CLAUDE_CONFIG_DIR"] = Path.Combine(Data, "claude-config"),
            });
            while (Window == 0 || !IsWindowVisible(Window) || Region.W < 10)
            {
                if (App.HasExited) throw new Failure("the app exited at once");
                if (Ms(StartedAt) > 40000) { App.Kill(); throw new Failure("no island window"); }
                Window = FindWindow(null, "ISLAND");
                Thread.Sleep(1);
            }
            _ = GetWindowThreadProcessId(Window, out var owner);
            if (owner != App.Id) throw new Failure("the window belongs to another process");
            VisibleMs = Ms(StartedAt);
        }

        private static int s_count;
        public string Data { get; }
        public Process App { get; }
        public long StartedAt { get; }
        public double VisibleMs { get; }
        public nint Window { get; private set; }
        public RECT Region => RegionOf(Window);

        public void Settle()
        {
            var last = Region; var stable = 0;
            WaitFor(() => { var r = Region; stable = r.Equals(last) ? stable + 1 : 0; last = r; return stable >= 7; }, 6);
        }

        public void Memory(string when)
        {
            var m = ProcessProbe.Read("Island.exe", App.Id);
            h.Measure($"perf_{when}_private_working_set_mb", m.PrivateWorkingSet / 1048576.0);
            h.Measure($"perf_{when}_working_set_mb", m.WorkingSet / 1048576.0);
            h.Measure($"perf_{when}_private_bytes_mb", m.PrivateBytes / 1048576.0);
            h.Measure($"perf_{when}_threads", m.Threads.Length);
            h.Measure($"perf_{when}_handles", m.Handles);
            h.Measure($"perf_{when}_gdi", ProcessProbe.GdiObjects(App));
            h.Measure($"perf_{when}_user", ProcessProbe.UserObjects(App));
            var map = ProcessProbe.WorkingSetMap(App);
            h.Measure($"perf_{when}_dotnet_heap_mb", map.DotnetHeapMb);
            h.Measure($"perf_{when}_shared_mb", map.SharedMb);
            File.WriteAllText(Path.Combine(h.OutDir, $"performance-memory-{when}.txt"), map.Text);
        }

        public void Dispose()
        {
            if (!App.HasExited) { App.Kill(); App.WaitForExit(5000); }
            App.Dispose();
            var errors = Path.Combine(Data, "logs", "errors.log");
            if (File.Exists(errors)) s_error ??= File.ReadLines(errors).FirstOrDefault() ?? "empty";
            try { Directory.Delete(Data, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private readonly record struct Reaction(double Pixel, double Region, List<double> Intervals, string Last);
    private static string Show(RECT r) => $"{r.L},{r.T} {r.W}x{r.H}";

    /// <summary>Performs an input on a resting island and follows the screen until it rests again.</summary>
    private static Reaction Act(Session s, ScreenWatch watch, Action input)
    {
        s.Settle();
        watch.WaitForRest();
        var before = s.Region;
        var region = double.NaN;
        var start = Stopwatch.GetTimestamp();
        input();
        while (Ms(start) < 1000 && double.IsNaN(region))
        {
            if (!s.Region.Equals(before)) region = Ms(start);
            else Thread.Sleep(1);
        }
        s.Settle();
        watch.WaitForRest();
        var frames = watch.Since(start);
        // A blinking caret or a late icon after a rest is not part of the transition.
        var end = 1;
        while (end < frames.Count && Ms(frames[end - 1].At, frames[end].At) < 250) end++;
        return new(frames.Count == 0 ? double.NaN : Ms(start, frames[0].At), region,
            [.. Enumerable.Range(1, Math.Max(0, Math.Min(end, frames.Count) - 1)).Select(i => Ms(frames[i - 1].At, frames[i].At))],
            frames.Count == 0 ? "" : $"first {Show(frames[0].Dirty)}, last {Show(frames[^1].Dirty)}");
    }

    private static void Close(Session s, ScreenWatch? watch)
    {
        for (var i = 0; i < 3 && s.Region.H > 40; i++) { Press(Escape); Thread.Sleep(600); }
        s.Settle();
        watch?.WaitForRest();
    }

    private static void Away(Session s, ScreenWatch watch) { Move(40, ScreenHeight - 120); Thread.Sleep(600); s.Settle(); watch.WaitForRest(); }

    // Positions from HomeView's layout, because looking them up would need UI Automation.
    private static void PointAtHomeSettings(Session s) { var r = s.Region; Move(r.L + r.W / 2 + 172, r.T + 30); Thread.Sleep(400); }
    private static void ClickHomeTile(Session s, int index) { var r = s.Region; Click(r.L + r.W / 2 - 188 + (int)((index + 0.5) * 75.2), r.T + 84); }

    private static void UseEveryPanel(Session s)
    {
        foreach (var text in new[] { "First note", "https://example.com/", "Second note" }) { SetClipboard(text); Thread.Sleep(300); }
        for (var tile = 0; tile < 5; tile++) // agents, usage, files, clipboard, apps
        {
            Press(0x11, 0x12, Home); Thread.Sleep(900);
            if (s.Region.H < 60) throw new Failure("home did not open");
            var home = s.Region;
            ClickHomeTile(s, tile); Thread.Sleep(1200);
            h.Shot($"performance-panel-{tile}");
            if (tile > 0 && s.Region.Equals(home)) throw new Failure($"home tile {tile} did not open a panel"); // an empty agents panel is as large as home
            if (tile == 4) { Type("a"); Thread.Sleep(1200); Press(Escape); }
            Close(s, null);
        }
        Press(0x11, 0x12, Home); Thread.Sleep(900);
        PointAtHomeSettings(s); Down(); Up(); Thread.Sleep(1200);
        if (s.Region.H < 250) throw new Failure("settings did not open");
        for (var section = 0; section < 8; section++) // the list shows about nine; Escape returns to it
        {
            var r = s.Region;
            Click(r.L + r.W / 2, r.T + 72 + section * 40); Thread.Sleep(700);
            Press(Escape); Thread.Sleep(500);
        }
        Close(s, null);
        using var player = TestPlayer.Start(tracks: 5);
        WaitFor(() => s.Region.H is > 28 and < 60, 15);
        Press(0x11, 0x12, Home); Thread.Sleep(1500);
        player?.Send("next"); Thread.Sleep(1200);
        Close(s, null);
        player?.Send("exit");
        WaitFor(() => s.Region.H < 28, 10);
        Move(40, ScreenHeight - 120);
    }

    // ---- reporting ------------------------------------------------------------------------------------------------

    private static double Ms(long from, long? to = null) => Stopwatch.GetElapsedTime(from, to ?? Stopwatch.GetTimestamp()).TotalMilliseconds;
    private static double Median(IEnumerable<double> values) { var v = values.Order().ToArray(); return v.Length == 0 ? double.NaN : v[v.Length / 2]; }
    private static string Key(string name) => name.Replace(' ', '_');

    private static void Report(string name, IEnumerable<double> values)
    {
        var v = values.Order().ToArray();
        h.Measure($"perf_{name}_n", v.Length);
        if (v.Length == 0) return;
        h.Measure($"perf_{name}_mean", v.Average());
        h.Measure($"perf_{name}_median", Median(v));
        h.Measure($"perf_{name}_p95", v[(int)Math.Ceiling(v.Length * 0.95) - 1]);
        h.Measure($"perf_{name}_max", v[^1]);
    }

    private static void Detail(string line)
    {
        s_details.AppendLine(line);
        File.WriteAllText(Path.Combine(h.OutDir, "performance-details.txt"), s_details.ToString());
    }
}
