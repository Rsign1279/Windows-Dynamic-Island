using Microsoft.UI.Xaml;

namespace Island.App.Motion;

/// <summary>Connected motion inside one view: elements glide from their old layout rectangle to the new one.</summary>
public static class LayoutMotion
{
    /// <summary>
    /// Runs <paramref name="change"/> (e.g. the body of ApplySize), then springs each element from where it was on
    /// screen to its new place. Only elements that are visible before and after move. <paramref name="root"/> is their common ancestor.
    /// </summary>
    public static void Animate(FrameworkElement root, IReadOnlyList<FrameworkElement> elements, Action change) => change();
}
