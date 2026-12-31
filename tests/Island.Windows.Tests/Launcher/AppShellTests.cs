using System.Diagnostics;
using Island.Core.Clipboard;
using Island.Core.Launcher;
using Island.Core.Platform;
using Island.Windows.Launcher;

namespace Island.Windows.Tests.Launcher;

public class AppShellTests
{
    /// <summary>English names, as on the CI image, and the process each one starts.</summary>
    private static readonly (string App, string Process)[] Known =
        [("Notepad", "notepad"), ("Command Prompt", "cmd"), ("Calculator", "CalculatorApp"), ("Windows PowerShell", "powershell")];

    private readonly AppShell _shell = new(NullLog.Instance);

    private static LaunchItem Item(InstalledApp app) =>
        new("app:" + app.AppId, app.Name, app.AppId.Contains('!') ? LaunchKind.PackagedApp : LaunchKind.Win32App, app.AppId);

    [Fact]
    public async Task Installed_apps_have_ids_and_icons()
    {
        var apps = await _shell.GetAppsAsync();
        Assert.True(apps.Count > 5, $"Only {apps.Count} apps");
        Assert.Equal(apps.Count, apps.Select(a => a.AppId).Distinct().Count());
        var icons = 0;
        foreach (var app in apps.Take(20))
            if (await _shell.GetIconAsync(Item(app), 48) is { } png && Png.TryMeasure(png, out _, out _, out _)) icons++;
        Assert.True(icons >= Math.Min(20, apps.Count) * 3 / 4, $"Only {icons} icons");
    }

    [Fact]
    public async Task Launches_an_installed_app()
    {
        var apps = await _shell.GetAppsAsync();
        var (app, process) = Known.Select(k => (App: apps.FirstOrDefault(a => a.Name == k.App), k.Process)).FirstOrDefault(k => k.App is not null);
        Assert.True(app is not null, "None of the known apps found in: " + string.Join(", ", apps.Select(a => a.Name)));
        await AssertStarts(process, () => _shell.LaunchAsync(Item(app!)));
    }

    [Fact]
    public async Task Launches_a_program_by_path() =>
        await AssertStarts("charmap", () => _shell.LaunchAsync(new("custom:1", "Character Map", LaunchKind.Executable, Path.Combine(Environment.SystemDirectory, "charmap.exe"))));

    [Fact]
    public async Task Reports_targets_that_do_not_exist()
    {
        Assert.NotNull(await _shell.LaunchAsync(new("custom:1", "x", LaunchKind.Executable, @"C:\no\such.exe")));
        Assert.NotNull(await _shell.LaunchAsync(new("custom:2", "x", LaunchKind.Folder, @"C:\no\such")));
        Assert.NotNull(await _shell.LaunchAsync(new("app:x", "x", LaunchKind.Win32App, "No.Such.App.Id")));
    }

    private static async Task AssertStarts(string process, Func<Task<string?>> launch)
    {
        var before = Process.GetProcessesByName(process).Select(p => p.Id).ToHashSet();
        Assert.Null(await launch());
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(20))
        {
            var started = Process.GetProcessesByName(process).Where(p => !before.Contains(p.Id)).ToArray();
            foreach (var p in started) p.Kill();
            if (started.Length > 0) return;
            await Task.Delay(100);
        }
        Assert.Fail($"{process} did not start");
    }
}
