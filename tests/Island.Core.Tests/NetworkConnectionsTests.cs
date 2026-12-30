using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Island.Core.Platform;

namespace Island.Core.Tests;

public class NetworkConnectionsTests
{
    // Text that names an address without connecting to it. Add here only after checking that nothing requests it.
    private static readonly string[] NotRequested = ["example.com", "schemas.microsoft.com"];

    [Fact]
    public void Every_address_in_the_source_is_disclosed_and_every_disclosed_address_is_used()
    {
        var hosts = Directory.EnumerateFiles(SourceFolder(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin"))
            .Where(f => Path.GetFileName(f) != "NetworkConnections.cs")
            .SelectMany(File.ReadLines)
            .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal))
            .SelectMany(line => Regex.Matches(line, @"(?:https?|wss?)://([A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+)").Select(m => m.Groups[1].Value))
            .Except(NotRequested)
            .Order();

        Assert.Equal(NetworkConnections.All.Select(c => c.Host).Order(), hosts.Distinct());
    }

    private static string SourceFolder([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "../../src"));
}
