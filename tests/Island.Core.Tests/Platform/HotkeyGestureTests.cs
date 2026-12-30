using Island.Core.Platform;

namespace Island.Core.Tests.Platform;

public class HotkeyGestureTests
{
    [Theory]
    [InlineData("Ctrl+Alt+Space", "Ctrl+Alt+Space")]
    [InlineData("alt + ctrl + i", "Ctrl+Alt+I")]
    [InlineData("Win+Shift+7", "Win+Shift+7")]
    [InlineData("F9", "F9")]
    [InlineData("Shift+F12", "Shift+F12")]
    public void Parses(string text, string canonical) => Assert.Equal(canonical, HotkeyGesture.Parse(text)?.ToString());

    [Theory]
    [InlineData("")] [InlineData(null)] [InlineData("A")] [InlineData("Shift+A")] [InlineData("Ctrl")] [InlineData("Ctrl+")]
    [InlineData("Ctrl+A+B")] [InlineData("Ctrl+Ctrl+A")] [InlineData("Ctrl+Nope")] [InlineData("F25")] [InlineData("Ctrl+é")] [InlineData("A+Ctrl")]
    public void Rejects(string? text) => Assert.Null(HotkeyGesture.Parse(text));
}
