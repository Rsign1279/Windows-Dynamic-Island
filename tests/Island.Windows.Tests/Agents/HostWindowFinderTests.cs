using System.Diagnostics;
using Island.Windows.Agents;

namespace Island.Windows.Tests.Agents;

public class HostWindowFinderTests
{
    [Fact]
    public async Task Finds_the_console_window_above_a_process()
    {
        // conhost.exe gives a classic console window whatever the default terminal is; ping stands in for the agent.
        using var host = Process.Start(new ProcessStartInfo("conhost.exe", "cmd.exe /c title island-finder-test&ping -n 60 127.0.0.1") { UseShellExecute = false })!;
        try
        {
            var title = "";
            for (var i = 0; i < 100 && !title.Contains("island-finder-test"); i++)
            {
                await Task.Delay(100);
                var agent = Process.GetProcessesByName("PING").FirstOrDefault(p => Hook.ProcessTree.Ancestors(p.Id).Any(n => n.Pid == host.Id));
                if (agent is not null) title = HostWindowFinder.Title(HostWindowFinder.Find(agent.Id, null));
            }
            Assert.Contains("island-finder-test", title);
        }
        finally { host.Kill(entireProcessTree: true); }
    }

    [Fact]
    public void Gives_up_on_a_process_that_does_not_exist() => Assert.False(HostWindowFinder.Focus(int.MaxValue - 3));
}
