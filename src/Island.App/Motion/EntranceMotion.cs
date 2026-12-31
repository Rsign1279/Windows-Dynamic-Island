using Microsoft.UI.Xaml;

namespace Island.App.Motion;

public static class EntranceMotion
{
    private const double Rise = 8;
    private const int MaxSteps = 6; // later elements arrive together, so a long list is not slow
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(28);

    /// <summary>Fades and lifts elements in, each a little after the one before. For content that was not visible.</summary>
    public static void Play(IReadOnlyList<FrameworkElement> elements, TimeSpan delay = default)
    {
        var profile = MotionDefaults.Profile;
        for (var i = 0; i < elements.Count; i++)
        {
            var motion = ElementMotion.For(elements[i]);
            var wait = profile.ReducedMotion ? delay : delay + Step * Math.Min(i, MaxSteps);
            motion.Opacity.Set(0);
            motion.Opacity.Animate(1, profile.FadeIn, wait);
            if (profile.ReducedMotion) continue;
            motion.Y.Set(Rise);
            motion.Y.Animate(0, profile.Content, wait);
        }
    }
}
