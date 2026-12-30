using System.Diagnostics;
using Island.E2E;
using static Island.E2E.Desktop;
using static Island.E2E.Harness;

if (args.Length < 2) { Console.Error.WriteLine("usage: Island.E2E <app folder> <output folder> [filter]"); return 2; }
Directory.CreateDirectory(args[1]);
var filter = args.Length > 2 ? args[2] : "";
using var h = new Harness(args[0], args[1]);
Directory.CreateDirectory(h.DataDir);
File.WriteAllText(Path.Combine(h.DataDir, "settings.json"), """{ "diagnosticLogging": true }""");
int midX = ScreenWidth / 2, farX = 40, farY = ScreenHeight - 120;
void Away() { Move(farX, farY); Thread.Sleep(500); h.Settle(); }

void Scenario(string name, Action body)
{
    if (name.Contains(filter, StringComparison.OrdinalIgnoreCase)) h.Run(name, body);
}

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

Scenario("Quit", () => Check(h.Quit() == 0, "the app did not quit cleanly"));

return h.AllPassed ? 0 : 1;
