using System.Diagnostics;
using System.Windows.Automation;
using Island.E2E;
using static Island.E2E.Desktop;
using static Island.E2E.Harness;

if (args.Length < 2) { Console.Error.WriteLine("usage: Island.E2E <app folder> <output folder> [filter]"); return 2; }
Directory.CreateDirectory(args[1]);
var filter = args.Length > 2 ? args[2] : "";
using var animations = new WindowsAnimations();
WindowsAnimations.Set(true);
using var h = new Harness(args[0], args[1]);
h.Measure("windows_animations_were_on", animations.WereOn ? 1 : 0);
Directory.CreateDirectory(h.DataDir);
File.WriteAllText(Path.Combine(h.DataDir, "settings.json"), """{ "diagnosticLogging": true }""");
var claudeConfig = Directory.CreateDirectory(Path.Combine(h.DataDir, "claude-config")).FullName;
int midX = ScreenWidth / 2, farX = 40, farY = ScreenHeight - 120;
void Away() { Move(farX, farY); Thread.Sleep(500); h.Settle(); }

void Scenario(string name, Action body)
{
    if (filter.Length == 0 || filter.Split('|').Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase))) h.Run(name, body);
}

h.WatchForeground();
Move(farX, farY);
h.Run("Launch", h.Launch);
if (h.Island == 0) return 1;
Thread.Sleep(2500);

Scenario("Dormant pill is small, centered and passive", () =>
{
    h.Settle();
    var r = h.Region;
    h.Shot("01-dormant");
    Check(r.W < 140 * 1.6 && r.H < 24, $"region {r.W}x{r.H}");
    Check(Math.Abs((r.L + r.R) / 2 - midX) <= 3, $"center {(r.L + r.R) / 2}, screen {midX}");
    Check(GetForegroundWindow() != h.Island, "the island took the foreground at startup");
    Check(WindowAt((r.L + r.R) / 2, (r.T + r.B) / 2) == h.Island, "the pill does not receive input");
    foreach (var (x, y) in new[] { (r.L - 6, r.T + 4), (r.R + 6, r.T + 4), (midX, r.B + 8), (midX - 200, 100) })
        Check(WindowAt(x, y) != h.Island, $"the transparent area at {x},{y} intercepts input");
});

Scenario("Hover and home", () =>
{
    h.Record("hover-home", 1.6, () => Glide(midX, 90, midX, h.Region.T + 5));
    Eventually(() => h.Region.H > 28, "hovering does not expand the pill");
    h.Settle(); h.Shot("02-hover");
    h.Record("open-home", 1.6, () => { Down(); Up(); });
    Eventually(() => h.Region.H > 60, "clicking does not open home");
    h.Settle(); h.Shot("03-home");
    File.WriteAllLines(Path.Combine(h.OutDir, "03-home.txt"), Texts(h.Island));
    Press(0x1B);
    Away();
    Eventually(() => h.Region.H < 24, "Escape does not close home");
});

Scenario("Settings", () =>
{
    Press(0x11, 0x12, (ushort)'I');
    Eventually(() => ByName(h.Island, "Settings") is not null, "home has no Settings");
    h.Settle();
    Check(ClickOn(h.Island, "Settings"), "cannot click Settings");
    Eventually(() => h.Region.H > 250, "settings did not open");
    h.Settle(); h.Shot("10-settings");
    File.WriteAllLines(Path.Combine(h.OutDir, "10-settings.txt"), Texts(h.Island));
    Press(0x1B); Away();
});

Scenario("Switches work with mouse and keyboard, and their page can be left at any moment", () =>
{
    const string name = "Finished tasks";
    var file = Path.Combine(h.DataDir, "settings.json");
    bool? IsOn() => ByName(h.Island, name) is { } e && e.TryGetCurrentPattern(TogglePattern.Pattern, out var p) ? ((TogglePattern)p).Current.ToggleState == ToggleState.On : null;
    void OpenPage() { Eventually(() => ByName(h.Island, "Notifications") is not null, "the list of pages is not there"); ClickOn(h.Island, "Notifications"); Eventually(() => IsOn() is not null, "no switch"); }
    OpenFromHome("Settings");
    OpenPage(); h.Settle(); h.Shot("11-switches");
    Check(IsOn() == true, "the switch does not start on");
    Check(h.Region.H < 400, $"the panel is {h.Region.H} high for a short page");
    ClickOn(h.Island, name); Eventually(() => IsOn() == false, "a click does not switch it off");
    Eventually(() => File.ReadAllText(file).Contains("\"notifyCompletion\": false"), "the change was not saved");
    Thread.Sleep(400); h.Shot("12-switch-off");
    Press(0x20); Eventually(() => IsOn() == true, "Space does not switch it on");
    // WinUI's own template failed here about once in ten times, and then never drew again.
    for (var i = 0; i < 20; i++) { Thread.Sleep(i * 20); Press(0x1B); OpenPage(); }
    Press(0x1B); h.Settle(); Press(0x1B); Away();
    Check(h.Region.H < 60, "Escape twice does not close the settings");
});

// ---- music: a real Windows media session published by tests/Island.TestMediaPlayer -------------------------------

Scenario("Music from Microsoft Edge", () =>
{
    using var edge = EdgePlayer.Start(Path.Combine(h.DataDir, "edge"));
    Check(edge is not null, "Edge is not installed");
    Eventually(() => edge!.Title.Contains("island-playing"), "Edge does not play", 40);
    Eventually(() => h.Region.H is > 28 and < 60 && h.Region.W > 100, "no compact music pill", 15);
    Thread.Sleep(1500); h.Settle(); h.Shot("15-edge-compact");
    Press(0x11, 0x12, (ushort)'I');
    Eventually(() => Shows(h.Island, "Played by Edge") && Shows(h.Island, "A real browser"), "title or artist is missing");
    h.Settle(); h.Shot("16-edge-expanded");
    File.WriteAllLines(Path.Combine(h.OutDir, "16-edge.txt"), Texts(h.Island));
    Check(ClickOn(h.Island, "Pause"), "no Pause button");
    Eventually(() => edge!.Title.Contains("island-paused"), "Edge did not pause");
    h.Settle(); Check(ClickOn(h.Island, "Play"), "no Play button");
    Eventually(() => edge!.Title.Contains("island-playing"), "Edge did not resume");
    Press(0x1B); Away();
});
Scenario("The island rests when the music app is gone", () => Eventually(() => h.Region.H < 24, "music is still shown", 15));

using var player = TestPlayer.Start(tracks: 40);
Scenario("Music appears without taking focus", () =>
{
    Check(player is not null, "the test player is not built");
    var before = GetForegroundWindow();
    Eventually(() => h.Region.H is > 28 and < 60 && h.Region.W > 100, "no compact music pill", 15);
    Thread.Sleep(1200); h.Settle(); h.Shot("20-music-compact");
    Check(GetForegroundWindow() == before, "the foreground window changed when music started");
});
Scenario("Music hover, expand and metadata", () =>
{
    h.Record("music-expand", 2.6, () => { Glide(midX, 120, midX, h.Region.T + 14, 15); Thread.Sleep(600); Down(); Up(); });
    Eventually(() => h.Region.H > 120, "the player did not expand");
    h.Settle(); Thread.Sleep(500); h.Shot("21-music-expanded");
    File.WriteAllLines(Path.Combine(h.OutDir, "21-music.txt"), Texts(h.Island));
    Check(Shows(h.Island, "Test Track 1") && Shows(h.Island, "Test Artist 1"), "title or artist is missing");
});
Scenario("Music buttons control the real session", () =>
{
    h.Record("music-next", 1.8, () => ClickOn(h.Island, "Next track"));
    Eventually(() => player!.Saw("COMMAND Next"), "Next did not reach the player");
    Eventually(() => Shows(h.Island, "Test Track 2"), "the island does not show track 2");
    h.Record("music-previous", 1.8, () => ClickOn(h.Island, "Previous track"));
    Eventually(() => player!.Saw("COMMAND Previous") && Shows(h.Island, "Test Track 1"), "Previous did not work");
    Check(ClickOn(h.Island, "Pause"), "no Pause button");
    Eventually(() => player!.Saw("STATE Paused") && ByName(h.Island, "Play") is not null, "Pause did not work");
    h.Settle(); h.Shot("22-music-paused");
    Check(ClickOn(h.Island, "Play"), "no Play button");
    Eventually(() => ByName(h.Island, "Pause") is not null, "Play did not work");
});
Scenario("Rapid skipping ends on the right track", () =>
{
    for (var i = 0; i < 12; i++) { ClickOn(h.Island, "Next track"); Thread.Sleep(60); }
    Thread.Sleep(800);
    var track = player!.CurrentTrack;
    Eventually(() => Shows(h.Island, $"Test Track {track}") && Shows(h.Island, $"Test Artist {track}"), $"the island does not show track {track}");
    player.Send("rapid");
    Thread.Sleep(4500);
    track = player.CurrentTrack;
    Eventually(() => Shows(h.Island, $"Test Track {track}"), $"after a burst the island does not show track {track}");
    h.Settle(); h.Shot("23-music-after-burst");
    h.Note = $"ended on track {track}";
    Press(0x1B); Away();
});
Scenario("Clicking elsewhere closes the panel", () =>
{
    Press(0x11, 0x12, (ushort)'I');
    Eventually(() => h.Region.H > 120, "the shortcut did not open the player");
    h.Settle();
    Click(farX, farY);
    Eventually(() => h.Region.H < 60, "the panel stayed open");
});

// ---- agents: the real relay with the documented Claude Code hook payloads --------------------------------------

string Json(string evt, string extra = "", string session = "e2e-1") =>
    $$"""{"session_id":"{{session}}","transcript_path":"","cwd":"C:\\src\\island-windows","hook_event_name":"{{evt}}"{{extra}}}""";
var bash = ""","tool_name":"Bash","tool_input":{"command":"dotnet build Island.slnx -c Release","description":"Build the solution"}""";
Scenario("A program that takes the front for a moment does not close the panel", () =>
{
    var shell = FindWindow("Progman", null);
    OpenFromHome("Settings");
    Eventually(() => GetForegroundWindow() == h.Island, "the panel is not in front");
    Check(BringToFront(shell), "the test could not take the front");
    Thread.Sleep(10);
    Check(BringToFront(h.Island), "the test could not give the front back");
    Thread.Sleep(600);
    Check(h.Region.H > 250 && ByName(h.Island, "General") is not null, "the panel closed");
    BringToFront(shell);
    Eventually(() => h.Region.H < 60, "the panel stays open although another window is in front");
    Away();
});
Scenario("Agent activity is shown beside music", () =>
{
    Eventually(() => Shows(h.Island, "Test Track"), "no music", 15);
    h.Hook("claude", Json("SessionStart", ""","source":"startup","model":"test" """));
    h.Hook("claude", Json("UserPromptSubmit", ""","prompt":"Fix the failing build" """));
    var r = h.Hook("claude", Json("PreToolUse", bash));
    Check(r is { Exit: 0, Output: "" }, $"exit {r.Exit}, output '{r.Output}'");
    h.Measure("hook_roundtrip_ms", r.Took.TotalMilliseconds);
    Eventually(() => Find(h.Island, i => i.Name.Contains("Build the solution")) is not null && ByName(h.Island, "Now playing") is not null, "no agent activity, or no music beside it");
    h.Settle(); h.Shot("30-music-and-agent");
});
Scenario("Approval: review, then allow", () =>
{
    var before = GetForegroundWindow();
    var hook = Task.Run(() => h.Hook("claude", Json("PermissionRequest", bash)));
    Eventually(() => Shows(h.Island, "requires attention"), "no approval card", 8);
    h.Settle(); h.Shot("31-approval");
    Check(GetForegroundWindow() == before, "the approval took the keyboard focus");
    Check(ByName(h.Island, "Allow once") is null, "Allow is offered before the command has been reviewed");
    h.Record("approval-review", 1.8, () => ClickOn(h.Island, "Review request"));
    Eventually(() => Shows(h.Island, "dotnet build Island.slnx -c Release"), "the full command is not shown");
    h.Settle(); Thread.Sleep(900); h.Shot("32-approval-review");
    File.WriteAllLines(Path.Combine(h.OutDir, "32-approval.txt"), Texts(h.Island));
    Check(!hook.IsCompleted, "the hook returned before a decision");
    Check(ClickOn(h.Island, "Allow once"), "no Allow once button");
    Check(hook.Wait(8000), "the decision did not reach the hook");
    h.Note = hook.Result.Output.Trim();
    Check(hook.Result.Output.Contains("\"allow\""), $"output '{hook.Result.Output}'");
    Away();
});
Scenario("Approval: deny", () =>
{
    var hook = Task.Run(() => h.Hook("claude", Json("PermissionRequest", ""","tool_name":"Bash","tool_input":{"command":"rm -rf build"}""")));
    Eventually(() => Shows(h.Island, "requires attention"), "no approval card", 8);
    h.Settle(); ClickOn(h.Island, "Review request");
    Eventually(() => ByName(h.Island, "Deny") is not null, "no Deny button");
    h.Settle(); Thread.Sleep(700);
    Check(ClickOn(h.Island, "Deny"), "cannot click Deny");
    Check(hook.Wait(8000) && hook.Result.Output.Contains("\"deny\""), "the denial did not reach the hook");
    Away();
});
Scenario("Approval while a panel is open: a pill, not an interruption", () =>
{
    OpenFromHome("Settings");
    Eventually(() => ByName(h.Island, "General") is not null, "the settings did not open");
    var hook = Task.Run(() => h.Hook("claude", Json("PermissionRequest", bash)));
    Eventually(() => ByName(h.Island, "An agent needs your approval") is not null, "nothing tells about the request");
    h.Settle(); h.Shot("38-approval-pill");
    Check(ByName(h.Island, "General") is not null, "the request replaced the panel in use");
    ClickOn(h.Island, "An agent needs your approval");
    Eventually(() => ByName(h.Island, "Review request") is not null, "the pill does not open the request");
    h.Settle(); ClickOn(h.Island, "Review request");
    Eventually(() => ByName(h.Island, "Deny") is not null, "no Deny button");
    h.Settle(); Thread.Sleep(900);
    Check(ClickOn(h.Island, "Deny"), "no Deny button");
    Check(hook.Wait(5000) && hook.Result.Output.Contains("\"deny\""), "the decision did not reach the agent");
    Press(0x1B); Thread.Sleep(300); Press(0x1B); Away();
});
Scenario("Agent list", () =>
{
    h.Hook("claude", Json("PreToolUse", ""","tool_name":"Edit","tool_input":{"file_path":"C:\\src\\island-windows\\README.md"}"""));
    h.Hook("claude", Json("SessionStart", "", "e2e-2"));
    h.Hook("claude", Json("PreToolUse", ""","tool_name":"Bash","tool_input":{"command":"dotnet test"}""", "e2e-2"));
    Press(0x11, 0x12, (ushort)'I');
    Eventually(() => Shows(h.Island, "island-windows"), "the project is not listed");
    h.Settle(); h.Shot("33-agents");
    File.WriteAllLines(Path.Combine(h.OutDir, "33-agents.txt"), Texts(h.Island));
    Press(0x1B); Away();
});
Scenario("Completion returns to music by itself", () =>
{
    h.Hook("claude", Json("Stop")); h.Hook("claude", Json("Stop", "", "e2e-2"));
    Eventually(() => Shows(h.Island, "finished"), "no completion message");
    h.Settle(); h.Shot("34-completed");
    Eventually(() => h.Region.H is > 28 and < 48, "the message did not go away", 12);
    h.Hook("claude", Json("SessionEnd")); h.Hook("claude", Json("SessionEnd", "", "e2e-2"));
});

// ---- usage: the documented status line payload, sent through the relay ------------------------------------------

// ---- the real Claude Code program, connected the way a person does it ----------------------------------------------

if (RealClaude.Bin is not null)
{
    using var claude = new RealClaude(claudeConfig);
    var settingsFile = Path.Combine(claudeConfig, "settings.json");
    void OpenAgentSettings()
    {
        OpenFromHome("Settings");
        Eventually(() => ByName(h.Island, "Coding agents") is not null, "no Coding agents page"); h.Settle();
        ClickOn(h.Island, "Coding agents");
    }
    void CloseSettings()
    {
        Press(0x1B); h.Settle(); // from the page to the list
        Press(0x1B); Away();
        Eventually(() => h.Region.H < 60, "Escape twice does not close the settings");
    }
    Scenario("Claude Code: connect in the settings", () =>
    {
        File.WriteAllText(settingsFile, """{ "cleanupPeriodDays": 33 }""");
        OpenAgentSettings();
        Eventually(() => ByName(h.Island, "Connect Claude Code") is not null, "cannot connect Claude Code", 10);
        h.Settle(); ClickOn(h.Island, "Connect Claude Code");
        Eventually(() => ByName(h.Island, "Remove Claude Code") is not null, "Claude Code is not connected", 25);
        h.Settle(); h.Shot("35-claude-connected");
        var text = File.ReadAllText(settingsFile);
        Check(text.Contains("PermissionRequest") && text.Contains("\"cleanupPeriodDays\": 33"), "the hooks are missing, or the user's own setting is gone");
        CloseSettings();
    });
    foreach (var allow in new[] { true, false })
        Scenario($"Claude Code: {(allow ? "allow" : "deny")} a real request", () =>
        {
            var project = Path.Combine(h.DataDir, allow ? "real-allow" : "real-deny");
            var run = claude.Run(project, Path.Combine(h.OutDir, allow ? "36-real-debug.log" : "37-real-debug.log"));
            try
            {
            Check(WaitFor(() => run.IsCompleted || Shows(h.Island, "requires attention"), 100) && !run.IsCompleted, $"no approval card; {(run.IsCompleted ? run.Result.Output : "still running")}");
            h.Settle(); h.Shot(allow ? "36-real-approval" : "37-real-approval-deny");
            ClickOn(h.Island, "Review request");
            Eventually(() => Shows(h.Island, "echo hi > made.txt"), "the command is not shown");
            h.Settle(); Thread.Sleep(900);
            Check(!File.Exists(Path.Combine(project, "made.txt")), "the command ran before it was allowed");
            Check(ClickOn(h.Island, allow ? "Allow once" : "Deny"), "no such button");
            Check(run.Wait(90_000), "Claude Code did not finish");
            h.Note = $"exit {run.Result.Exit}, command ran: {File.Exists(Path.Combine(project, "made.txt"))}";
            File.WriteAllText(Path.Combine(h.OutDir, allow ? "36-real.json" : "37-real.json"), run.Result.Output);
            Check(File.Exists(Path.Combine(project, "made.txt")) == allow, allow ? "Claude Code did not run the allowed command" : "Claude Code ran a denied command");
            Away();
            }
            finally { claude.Abort(); }
        });
    Scenario("Claude Code: disconnect", () =>
    {
        OpenAgentSettings();
        Eventually(() => ByName(h.Island, "Remove Claude Code") is not null, "cannot disconnect", 10);
        h.Settle(); ClickOn(h.Island, "Remove Claude Code");
        Eventually(() => ByName(h.Island, "Connect Claude Code") is not null, "still connected", 10);
        var text = File.ReadAllText(settingsFile);
        Check(!text.Contains("island-hook") && text.Contains("\"cleanupPeriodDays\": 33"), "the hooks are still there, or the user's own setting is gone");
        CloseSettings();
    });
}

Scenario("Usage dashboard", () =>
{
    var reset = DateTimeOffset.UtcNow.AddHours(3).ToUnixTimeSeconds();
    var week = DateTimeOffset.UtcNow.AddDays(4).ToUnixTimeSeconds();
    h.Hook("statusline", $$$"""{"session_id":"e2e-3","cwd":"C:\\src","model":{"id":"test","display_name":"Test"},"version":"2.1.80","rate_limits":{"five_hour":{"used_percentage":42.4,"resets_at":{{{reset}}} },"seven_day":{"used_percentage":63.9,"resets_at":{{{week}}} } } }""");
    OpenFromHome("Usage");
    Eventually(() => Shows(h.Island, "Claude Code"), "Claude Code is not listed");
    h.Settle(); Move(farX, farY); Thread.Sleep(600); h.Shot("40-usage");
    File.WriteAllLines(Path.Combine(h.OutDir, "40-usage.txt"), Texts(h.Island));
    Check(Shows(h.Island, "42%") || Shows(h.Island, "63%"), "the reported percentage is not shown");
    // UI Automation reports what is left of a button after clipping.
    var quiet = ByName(h.Island, Texts(h.Island).Select(t => t.Split(':', 2)[1]).First(t => t.EndsWith(" not connected")))!.Current.BoundingRectangle;
    Check(quiet.Width >= 375, $"the highlight of a row is cut off at {quiet.Width}");
    Press(0x1B); Away();
});

// ---- clipboard, launcher, files ---------------------------------------------------------------------------------

Scenario("Clipboard history", () =>
{
    foreach (var text in new[] { "First note for the test", "https://example.com/island", "Second note for the test" }) { SetClipboard(text); Thread.Sleep(400); }
    var before = GetForegroundWindow();
    Press(0x11, 0x12, (ushort)'V');
    Eventually(() => Shows(h.Island, "Second note for the test") && Shows(h.Island, "First note for the test"), "copied text is not listed");
    h.Settle(); h.Shot("50-clipboard");
    File.WriteAllLines(Path.Combine(h.OutDir, "50-clipboard.txt"), Texts(h.Island));
    Type("first");
    Eventually(() => !Shows(h.Island, "Second note for the test"), "search does not filter");
    h.Shot("51-clipboard-search");
    Press(0x0D);
    Eventually(() => GetClipboard() == "First note for the test", "Enter did not copy the item");
    Eventually(() => h.Region.H < 60, "the panel did not close after copying");
    Check(GetForegroundWindow() == before, "focus did not return to the previous window");
    Away();
});
Scenario("A panel that is reopened at once starts afresh", () =>
{
    foreach (var pause in new[] { 0, 60, 120, 180, 240 })
    {
        Press(0x11, 0x12, (ushort)'V');
        Eventually(() => Shows(h.Island, "Second note for the test"), $"the list is still filtered by the last search ({pause} ms)");
        Type("first");
        Eventually(() => !Shows(h.Island, "Second note for the test"), "search does not filter");
        Press(0x0D);
        Eventually(() => Foreground() != "" && GetForegroundWindow() != h.Island, "the panel did not close");
        Thread.Sleep(pause);
    }
    Away();
});
Scenario("No invisible area stays after closing", () =>
{
    for (var i = 0; i < 16; i++) // closed at another moment of the opening motion every time
    {
        Press(0x11, 0x12, (ushort)'V');
        Eventually(() => h.Region.H > 200, "the panel did not open");
        Thread.Sleep(100 + i * 50);
        Press(0x1B);
        Eventually(() => h.Region.H < 60, $"the area of the panel stayed, closed {100 + i * 50} ms after opening", 3);
    }
    Away();
});
Scenario("Secrets are not recorded", () =>
{
    SetClipboard("ghp_" + "0123456789abcdefghijABCDEFGHIJ012345"); Thread.Sleep(500);
    Press(0x11, 0x12, (ushort)'V');
    Eventually(() => h.Region.H > 100, "the clipboard did not open"); h.Settle();
    Check(!Shows(h.Island, "ghp_"), "a token was recorded");
    Press(0x1B); Away();
});
Scenario("Launcher finds and starts an app", () =>
{
    foreach (var p in Process.GetProcessesByName("charmap")) p.Kill();
    Press(0x11, 0x12, 0x20);
    Eventually(() => h.Region.H > 100, "the launcher did not open"); h.Settle(); Thread.Sleep(800); h.Shot("60-launcher");
    Type("character map");
    Eventually(() => Shows(h.Island, "Character Map"), "Character Map is not found", 10);
    h.Settle(); Thread.Sleep(500); h.Shot("61-launcher-search");
    File.WriteAllLines(Path.Combine(h.OutDir, "61-launcher.txt"), Texts(h.Island));
    h.Record("launch", 1.5, () => Press(0x0D));
    Eventually(() => Process.GetProcessesByName("charmap").Length > 0, "the app did not start", 10);
    foreach (var p in Process.GetProcessesByName("charmap")) p.Kill();
    Away();
});
Scenario("Files dragged from File Explorer stay on the shelf", () =>
{
    static System.Windows.Automation.AutomationElement? Row(nint w) => ByName(w, "Report.pdf") ?? ByName(w, "Report"); // extensions may be hidden
    var folder = Directory.CreateDirectory(Path.Combine(h.DataDir, "drag")).FullName;
    var file = Path.Combine(folder, "Report.pdf");
    File.WriteAllText(file, "test"); 
    Process.Start("explorer.exe", folder);
    nint explorer = 0;
    Eventually(() => (explorer = FindWindow("CabinetWClass", null)) != 0 && Row(explorer) is not null, "Explorer did not open", 15);
    Thread.Sleep(1200);
    var box = Row(explorer)!.Current.BoundingRectangle;
    int x = (int)(box.X + Math.Min(30, box.Width / 2)), y = (int)(box.Y + box.Height / 2);
    h.Record("file-drop", 4.5, () =>
    {
        Move(x, y); Thread.Sleep(150); Down(); Thread.Sleep(200);
        Glide(x, y, midX, h.Region.T + 16, 45, 15);
        for (var i = 0; i < 30; i++) { Move(midX + i % 3, h.Region.T + 18); Thread.Sleep(30); }
        Up();
    });
    Eventually(() => Shows(h.Island, "Report.pdf"), "the file is not on the shelf");
    h.Settle(); Thread.Sleep(500); h.Shot("70-shelf");
    File.WriteAllLines(Path.Combine(h.OutDir, "70-shelf.txt"), Texts(h.Island));
    Check(File.Exists(file), "the original file is gone");
    var header = ByName(h.Island, "Remove all from shelf")!.Current.BoundingRectangle;
    var tile = ByName(h.Island, "Report.pdf, file")!.Current.BoundingRectangle;
    var footer = ByName(h.Island, "Files stay where they are")!.Current.BoundingRectangle;
    Check(Math.Abs(tile.Height - 84) < 1 && tile.Top - header.Bottom is >= 0 and <= 8 && footer.Top > tile.Bottom,
        $"the tile is out of place: header {header}, tile {tile}, footer {footer}");
    CloseWindow(explorer);
    Press(0x1B); Away();
});

// ---- robustness ---------------------------------------------------------------------------------------------------

Scenario("Hides behind a fullscreen window and returns", () =>
{
    using var full = FullscreenWindow.Show();
    Eventually(() => !IsWindowVisible(h.Island) || h.Region.H < 2, $"the island covers a fullscreen window; {full.Describe()}", 6);
    h.Shot("80-fullscreen");
    full.Dispose();
    Eventually(() => IsWindowVisible(h.Island) && h.Region.H > 5, "the island did not return", 6);
    Check(GetForegroundWindow() != h.Island, "the island took the keyboard when the last window closed");
});
Scenario("Works while the Start menu is open", () =>
{
    // Windows does not let another program take the keyboard now, so the panel never becomes the active window.
    Press(0x5B); Thread.Sleep(1500);
    Move(midX, h.Region.T + 8); Thread.Sleep(700); h.Settle();
    Click(midX, h.Region.T + 14);
    Eventually(() => h.Region.H > 60, "nothing opened");
    h.Settle(); h.Shot("81-start-menu", full: true);
    Click(farX, farY - 200); Thread.Sleep(300); Click(farX, farY - 200);
    Eventually(() => h.Region.H < 60, "clicking elsewhere does not close the panel");
    if (ClassOf(GetForegroundWindow()) == "Windows.UI.Core.CoreWindow") Press(0x1B);
    Away();
});
Scenario("Starting it again opens it, ready to type", () =>
{
    Press(0x11, 0x12, 0x20); Eventually(() => h.Region.H > 100, "the launcher did not open"); h.Settle(); Press(0x1B); Away();
    using (var second = h.Start()) Check(second.WaitForExit(10000) && second.ExitCode == 0, "the second instance stays");
    Eventually(() => h.Region.H > 60, "the island did not open");
    using (var third = h.Start()) third.WaitForExit(10000);
    Thread.Sleep(800);
    Check(h.Region.H > 60, "starting it once more closed the panel");
    Press(0x1B); Away();
    Eventually(() => h.Region.H < 60, "Escape does not close it");
});
Scenario("High contrast gives the island an outline at once", () =>
{
    var was = HighContrast.Get();
    try
    {
        HighContrast.Set(true); Thread.Sleep(3000);
        Move(midX, h.Region.T + 8); Thread.Sleep(700); h.Settle();
        Press(0x11, 0x12, 0x49); // Ctrl+Alt+I
        Eventually(() => h.Region.H > 100, "the island did not open"); h.Settle(); Thread.Sleep(500);
        h.Shot("82-high-contrast");
        using var edge = Capture(midX, h.Region.T + h.Region.H - 6, 1, 6);
        Check(Enumerable.Range(0, 6).Any(y => edge.GetPixel(0, y) is { R: > 200, G: > 200, B: > 200 }), "no white outline at the bottom edge");
        Press(0x1B); Away();
    }
    finally { HighContrast.Set(was); Thread.Sleep(3000); }
    Move(midX, h.Region.T + 8); Thread.Sleep(700); Press(0x11, 0x12, 0x49);
    Eventually(() => h.Region.H > 100, "the island did not open afterwards"); h.Settle(); Thread.Sleep(500);
    using var plain = Capture(midX, h.Region.T + h.Region.H - 6, 1, 5); // the shadow below is never this bright, even on white
    Check(Enumerable.Range(0, 5).All(y => plain.GetPixel(0, y).R < 200), "the outline stays after high contrast was turned off");
    Press(0x1B); Away();
});
Scenario("Follows Windows' animation setting while running", () =>
{
    double CloseMs()
    {
        Press(0x11, 0x12, 0x49);
        Eventually(() => h.Region.H > 100, "the island did not open"); h.Settle();
        Press(0x1B);
        Eventually(() => GetForegroundWindow() != h.Island, "the island did not close"); // now the motion begins, if there is one
        var watch = Stopwatch.StartNew();
        Eventually(() => h.Region.H < 60, "the area of the panel stayed");
        return watch.Elapsed.TotalMilliseconds;
    }
    void Say(string what) => File.AppendAllText(Path.Combine(h.OutDir, "animations.txt"), $"{DateTime.Now:HH:mm:ss.fff} {what}\n");
    Say("off"); WindowsAnimations.Set(false); Say("off returned"); Thread.Sleep(9000);
    Say("on"); WindowsAnimations.Set(true); Say("on returned"); Thread.Sleep(9000);
    var moving = CloseMs();
    double still;
    try { WindowsAnimations.Set(false); Thread.Sleep(1500); still = CloseMs(); }
    finally { WindowsAnimations.Set(true); }
    Thread.Sleep(1500);
    var again = CloseMs();
    h.Note = $"closing takes {moving:0} ms, {still:0} ms without animations, then {again:0} ms";
    Check(moving > 250 && still < 200 && again > 250, h.Note);
    Away();
});
Scenario("Survives an Explorer restart", () =>
{
    foreach (var p in Process.GetProcessesByName("explorer")) p.Kill();
    Thread.Sleep(1500);
    if (Process.GetProcessesByName("explorer").Length == 0) Process.Start("explorer.exe");
    Eventually(() => FindWindow("Shell_TrayWnd", null) != 0, "the taskbar did not come back", 25);
    Thread.Sleep(2500);
    Check(IsWindowVisible(h.Island), "the island is gone");
    Check(WindowAt(midX, h.Region.T + 5) == h.Island, "the island is no longer on top");
});
Scenario("Idle resource use", () =>
{
    player?.Send("exit"); Away(); Thread.Sleep(3000);
    h.App.Refresh();
    var cpu = h.App.TotalProcessorTime; var sw = Stopwatch.StartNew();
    Thread.Sleep(20000);
    h.App.Refresh();
    h.Measure("idle_cpu_percent_of_machine", (h.App.TotalProcessorTime - cpu).TotalMilliseconds / sw.ElapsedMilliseconds * 100 / Environment.ProcessorCount);
    h.Measure("working_set_mb", h.App.WorkingSet64 / 1048576.0);
    h.Measure("private_mb", h.App.PrivateMemorySize64 / 1048576.0);
    h.Measure("handles", h.App.HandleCount);
});
Scenario("Panels opened 40 times do not leak", () =>
{
    void Cycle(int n) { for (var i = 0; i < n; i++) { Press(0x11, 0x12, i % 2 == 0 ? (ushort)'V' : (ushort)0x20); Thread.Sleep(220); Press(0x1B); Thread.Sleep(180); } }
    Cycle(20); Thread.Sleep(2000); h.App.Refresh(); var (m, n) = (h.App.PrivateMemorySize64, h.App.HandleCount);
    Cycle(40); Thread.Sleep(2000); h.App.Refresh();
    var growth = (h.App.PrivateMemorySize64 - m) / 1048576.0;
    h.Measure("growth_mb_after_40_panels", growth); h.Measure("handle_growth", h.App.HandleCount - n);
    Check(growth < 25, $"private memory grew by {growth:0.0} MB"); Check(h.App.HandleCount - n < 150, "handles leak");
});
Scenario("Quits cleanly and starts again with a damaged settings file", () =>
{
    var waiting = Task.Run(() => h.Hook("claude", Json("PermissionRequest", bash)));
    Eventually(() => Shows(h.Island, "requires attention"), "no approval card", 8);
    Check(h.Quit() == 0, "the app did not quit cleanly");
    Check(waiting.Wait(5000) && waiting.Result is { Exit: 0, Output: "" }, "quitting did not hand the open request back to the agent");
    File.WriteAllText(Path.Combine(h.DataDir, "settings.json"), "{ \"scale\": ");
    h.Launch(); Thread.Sleep(1500);
    Check(Directory.GetFiles(h.DataDir, "settings.corrupt-*").Length == 1, "the damaged file was not kept");
    Check(h.Quit() == 0, "the second instance did not quit cleanly");
});
Scenario("A restart replaces the running instance", () =>
{
    if (!h.IsRunning) { h.Launch(); Thread.Sleep(1500); }
    using (var restart = h.Start("--restart")) Check(restart.WaitForExit(15000) && restart.ExitCode == 0, "the restart did not finish");
    h.Adopt();
});
Scenario("Started behind a fullscreen window, it stays out of the way", () =>
{
    if (h.IsRunning) h.Quit();
    using var full = FullscreenWindow.Show();
    h.Launch(visible: false); Thread.Sleep(2500);
    Check(!IsWindowVisible(h.Island) || h.Region.H < 2, $"the island covers a fullscreen window; {full.Describe()}");
    full.Dispose();
    Eventually(() => IsWindowVisible(h.Island) && h.Region.H > 5, "the island did not appear afterwards", 6);
});
Scenario("The relay lets agents continue when Island is closed", () =>
{
    if (h.IsRunning) h.Quit();
    var r = h.Hook("claude", Json("PermissionRequest", bash));
    h.Measure("hook_closed_ms", r.Took.TotalMilliseconds);
    Check(r is { Exit: 0, Output: "" } && r.Took.TotalSeconds < 2, $"exit {r.Exit}, output '{r.Output}', {r.Took.TotalMilliseconds:0} ms");
});

// Takes about twenty minutes and measures instead of testing, so it has to be asked for.
if (filter.Contains("Performance", StringComparison.OrdinalIgnoreCase)) { player?.Send("exit"); Performance.Run(h, Scenario); }

Scenario("No unhandled error in the whole run", () =>
{
    if (h.IsRunning) h.Quit();
    var errors = Path.Combine(h.DataDir, "logs", "errors.log");
    Check(!File.Exists(errors), File.Exists(errors) ? File.ReadLines(errors).First() : "");
});

return h.AllPassed ? 0 : 1;

void OpenFromHome(string name)
{
    // The shortcut opens whatever is on the island; every panel but home has a Home button beside it.
    Press(0x11, 0x12, (ushort)'I');
    Eventually(() => h.Region.H > 60, "the shortcut did nothing"); h.Settle();
    if (ByName(h.Island, "Home") is not null) { ClickOn(h.Island, "Home"); Eventually(() => ByName(h.Island, name) is not null, "Home did not open"); h.Settle(); }
    if (ByName(h.Island, name) is null) { Press(0x1B); Away(); throw new Failure($"home does not offer {name}"); }
    ClickOn(h.Island, name); h.Settle();
}
