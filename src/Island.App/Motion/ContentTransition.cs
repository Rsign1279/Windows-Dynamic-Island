using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Island.App.Motion;

/// <summary>Cross-fades the island's content. The newest view always wins; nothing is queued.</summary>
/// <remarks>Views are added to the host on first use and collapsed, not removed, when they have left.</remarks>
public sealed partial class ContentTransition(Panel host) : IDisposable
{
    private const double Rise = 6, SmallScale = 0.94;
    private static readonly TimeSpan Overlap = TimeSpan.FromMilliseconds(40);
    private readonly Dictionary<FrameworkElement, OneShot> _leaving = [];

    public FrameworkElement? Current { get; private set; }

    /// <summary>Raised once when a view has completely left the screen: deactivate it here.</summary>
    public event Action<FrameworkElement>? Exited;

    /// <summary>Shows a view, or nothing. A view that is still leaving is brought back from where it is.</summary>
    public void Show(FrameworkElement? incoming)
    {
        if (incoming == Current) return;
        var outgoing = Current;
        Current = incoming;
        if (outgoing is not null) Leave(outgoing);
        if (incoming is not null) Enter(incoming, outgoing is null ? default : Overlap);
    }

    /// <summary>Drops all pending exits without raising <see cref="Exited"/>.</summary>
    public void Dispose()
    {
        foreach (var (view, pending) in _leaving)
        {
            pending.Cancel();
            ElementMotion.For(view).Finish();
            view.Visibility = Visibility.Collapsed;
        }
        _leaving.Clear();
        if (Current is not null) ElementMotion.For(Current).Finish();
    }

    private void Enter(FrameworkElement view, TimeSpan delay)
    {
        var profile = MotionDefaults.Profile;
        var motion = ElementMotion.For(view);
        if (_leaving.Remove(view, out var pending))
        {
            pending.Cancel();
            delay = default;
        }
        else
        {
            motion.Origin = new Vector2(0.5f, 0); // the island hangs from its top edge
            motion.Opacity.Set(0);
            motion.Y.Set(profile.ReducedMotion ? 0 : Rise);
            motion.ScaleX.Set(profile.ReducedMotion ? 1 : SmallScale);
            motion.ScaleY.Set(profile.ReducedMotion ? 1 : SmallScale);
            if (view.Parent is null) host.Children.Add(view);
            view.Visibility = Visibility.Visible;
            if (!profile.ReducedMotion && Parts(view) is { Length: > 1 } parts) EntranceMotion.Play(parts, delay);
        }
        view.IsHitTestVisible = true;
        motion.Opacity.Animate(1, profile.FadeIn, delay);
        motion.Y.Animate(0, profile.Content, delay);
        motion.ScaleX.Animate(1, profile.Content, delay);
        motion.ScaleY.Animate(1, profile.Content, delay);
    }

    private void Leave(FrameworkElement view)
    {
        var profile = MotionDefaults.Profile;
        var motion = ElementMotion.For(view);
        view.IsHitTestVisible = false;
        motion.Opacity.Animate(0, profile.FadeOut);
        if (!profile.ReducedMotion)
        {
            motion.ScaleX.Animate(SmallScale, profile.Contract);
            motion.ScaleY.Animate(SmallScale, profile.Contract);
        }
        var pending = _leaving[view] = new OneShot();
        pending.After(motion.Opacity.TimeToSettle, () =>
        {
            _leaving.Remove(view);
            view.Visibility = Visibility.Collapsed;
            motion.Finish();
            Exited?.Invoke(view);
        });
    }

    /// <summary>The view's visible sections: the children of its first panel that has more than one.</summary>
    private static FrameworkElement[] Parts(FrameworkElement view)
    {
        var panel = view as Panel;
        while (panel is { Children: [Panel only] }) panel = only;
        return panel is null ? [] : [.. panel.Children.OfType<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible)];
    }
}
