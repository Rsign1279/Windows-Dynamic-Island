namespace Island.Windows.Tests; public class Smoke { [Fact] public void Runs_on_windows() => Assert.True(OperatingSystem.IsWindows()); }
