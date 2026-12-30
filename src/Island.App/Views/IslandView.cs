using Island.Core.Activities;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Island.App.Views;

/// <summary>
/// Content for one activity kind. The shell owns geometry, clipping and entrance motion; a view only
/// lays out its content on a transparent background and reports how much room it wants.
/// All members are called on the UI thread.
/// </summary>
public abstract partial class IslandView : Grid
{
    /// <summary>Size of the black surface in DIPs at scale 1.0. Must be cheap; the shell calls it often.</summary>
    public abstract Size PreferredSize(IslandSize size);

    /// <summary>Raise when PreferredSize would now return something else; the shell morphs to it.</summary>
    public event Action? PreferredSizeChanged;
    protected void InvalidatePreferredSize() => PreferredSizeChanged?.Invoke();

    /// <summary>Rearrange for a size. Called before the view becomes visible and when the size changes.</summary>
    public abstract void ApplySize(IslandSize size);

    /// <summary>The view is about to be shown for this activity, or its activity was updated.</summary>
    public virtual void Bind(Activity activity) { }

    /// <summary>On screen: subscribe and start visual work. Always paired with <see cref="Deactivate"/>.</summary>
    public virtual void Activate() { }

    /// <summary>Off screen: unsubscribe and stop all timers, animations and capture.</summary>
    public virtual void Deactivate() { }

    /// <summary>Element that takes focus when the user opens this view, if it needs the keyboard.</summary>
    public virtual UIElement? InitialFocus => null;
}
