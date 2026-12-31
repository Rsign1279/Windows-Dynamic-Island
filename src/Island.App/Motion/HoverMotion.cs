using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace Island.App.Motion;

public static class HoverMotion
{
    /// <summary>Adds springy scale feedback for pointer hover and press. Call once per element.</summary>
    public static T Attach<T>(T element, double hover = 1.05, double pressed = 0.94) where T : FrameworkElement
    {
        var motion = ElementMotion.For(element);
        bool over = false, down = false;
        void Update()
        {
            var profile = MotionDefaults.Profile;
            var scale = profile.ReducedMotion ? 1 : down ? pressed : over ? hover : 1;
            motion.ScaleX.Animate(scale, profile.Hover);
            motion.ScaleY.Animate(scale, profile.Hover);
        }
        void On(RoutedEvent routed, Action change) =>
            // Buttons mark pointer events as handled.
            element.AddHandler(routed, new PointerEventHandler((_, _) => { change(); Update(); }), true);

        On(UIElement.PointerEnteredEvent, () => over = true);
        On(UIElement.PointerExitedEvent, () => over = down = false);
        On(UIElement.PointerPressedEvent, () => down = true);
        On(UIElement.PointerReleasedEvent, () => down = false);
        On(UIElement.PointerCanceledEvent, () => over = down = false);
        On(UIElement.PointerCaptureLostEvent, () => down = false);
        element.Unloaded += (_, _) =>
        {
            // The pointer may leave together with the element, without an event.
            if (element.IsLoaded) return;
            over = down = false;
            motion.ScaleX.Set(1);
            motion.ScaleY.Set(1);
        };
        return element;
    }
}
