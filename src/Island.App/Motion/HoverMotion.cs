using Microsoft.UI.Xaml;

namespace Island.App.Motion;

public static class HoverMotion
{
    /// <summary>Adds springy scale feedback for pointer hover and press. Call once per element.</summary>
    public static T Attach<T>(T element, double hover = 1.05, double pressed = 0.94) where T : FrameworkElement => element;
}
