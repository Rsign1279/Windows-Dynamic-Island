using System.Diagnostics;
using System.Runtime.InteropServices;
using Island.Windows.Agents;

namespace Island.Windows.Tests.Agents;

/// <summary>Not beside other tests, because it takes the console away from the whole test process.</summary>
[CollectionDefinition(nameof(HostWindowFinderTests), DisableParallelization = true)]
[Collection(nameof(HostWindowFinderTests))]
public class HostWindowFinderTests
{
    [Fact]
    public async Task Finds_the_console_window_above_a_process()
    {
        // conhost.exe gives a classic console window whatever the default terminal is; ping stands in for the agent.
        // It is started by the shell because it would become a pseudo console with the redirected handles of the test host.
        using var host = Process.Start(new ProcessStartInfo("conhost.exe", "cmd.exe /c title island-finder-test&ping -n 60 127.0.0.1") { UseShellExecute = true })!;
        try
        {
            // The test host usually has a console and then cannot attach to another one, so only the parent processes are searched.
            await ExpectWindow(host, "with a console");
            // Island has none, and asks the console of the agent.
            FreeConsole();
            await ExpectWindow(host, "without a console");
        }
        finally { host.Kill(entireProcessTree: true); }
    }

    private static async Task ExpectWindow(Process host, string circumstances)
    {
        Process? agent = null;
        var title = "";
        for (var i = 0; i < 100 && !title.Contains("island-finder-test"); i++)
        {
            await Task.Delay(100);
            agent = Process.GetProcessesByName("PING").FirstOrDefault(p => Hook.ProcessTree.Ancestors(p.Id).Any(n => n.Pid == host.Id));
            if (agent is not null) title = HostWindowFinder.Title(HostWindowFinder.Find(agent.Id, null));
        }
        Assert.True(title.Contains("island-finder-test"), $"{circumstances}, title \"{title}\"\nconhost {host.Id} exited: {host.HasExited}\nagent: "
            + (agent is null ? "not found" : string.Join(" < ", Hook.ProcessTree.Ancestors(agent.Id)))
            + "\nwindows: " + string.Join(", ", Process.GetProcesses().Where(p => p.MainWindowHandle != 0).Select(p => $"{p.ProcessName} {p.Id} \"{p.MainWindowTitle}\"")));
    }

    [Fact]
    public void Gives_up_on_a_process_that_does_not_exist() => Assert.False(HostWindowFinder.Focus(int.MaxValue - 3));

    [DllImport("kernel32")] private static extern bool FreeConsole();
}
