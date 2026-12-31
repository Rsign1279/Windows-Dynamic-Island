using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Island.App.Motion;

/// <summary>Connected motion inside one view: elements glide from their old layout rectangle to the new one.</summary>
public static class LayoutMotion
{
    /// <summary>
    /// Runs <paramref name="change"/> (e.g. the body of ApplySize), then springs each element from where it was on
    /// screen to its new place. Only elements that are visible before and after move. <paramref name="root"/> is their
    /// common ancestor and must already have the size it will keep, or get it inside <paramref name="change"/>.
    /// </summary>
    public static void Animate(FrameworkElement root, IReadOnlyList<FrameworkElement> elements, Action change)
    {
        if (!root.IsLoaded || MotionDefaults.Profile.ReducedMotion)
        {
            change();
            return;
        }
        var before = elements.Select(e => Measure(e, root)).ToArray();
        change();
        root.UpdateLayout();

        var spring = MotionDefaults.Profile.Content;
        for (var i = 0; i < elements.Count; i++)
        {
            if (before[i] is not { } old || Measure(elements[i], root) is not { } current || old == current) continue;
            var motion = ElementMotion.For(elements[i]);
            motion.X.Rebase(1, old.Center.X - current.Center.X, spring);
            motion.Y.Rebase(1, old.Center.Y - current.Center.Y, spring);
            if (old.Size == current.Size) continue;
            motion.ScaleX.Rebase(old.Size.X / current.Size.X, 0, spring);
            motion.ScaleY.Rebase(old.Size.Y / current.Size.Y, 0, spring);
        }
    }

    /// <summary>Layout position only; the running motion is not part of it. Null when the element takes no space.</summary>
    private static (Vector2 Center, Vector2 Size)? Measure(FrameworkElement element, FrameworkElement root)
    {
        var size = element.ActualSize;
        if (!(size.X > 0 && size.Y > 0)) return null;
        var center = size / 2;
        for (DependencyObject? e = element; e != root; e = VisualTreeHelper.GetParent(e))
        {
            if (e is not UIElement { Visibility: Visibility.Visible } ui) return null;
            center += new Vector2(ui.ActualOffset.X, ui.ActualOffset.Y);
        }
        return (center, size);
    }
}
