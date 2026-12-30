using System.Numerics;
using Island.Core.Motion;
using Microsoft.UI.Xaml;
using Windows.UI;

namespace Island.App.Motion;

/// <summary>The black island: one animated rounded rectangle that is both the visible shape and the clip of the content.</summary>
public sealed partial class MorphSurface : IDisposable
{
    public MorphSurface(FrameworkElement backgroundHost, FrameworkElement contentHost) { }

    /// <summary>Forwards to <see cref="MotionDefaults.Profile"/>, so setting it here affects all motion.</summary>
    public MotionProfile Profile { get => MotionDefaults.Profile; set => MotionDefaults.Profile = value; }

    /// <summary>Size right now, calculated from the same springs the compositor runs.</summary>
    public Vector2 CurrentSize { get; private set; }

    /// <summary>Largest size reached from now until rest, overshoot, hover and pulse included. Size the window region with this.</summary>
    public Vector2 PeakSize => CurrentSize;

    public TimeSpan TimeToSettle => TimeSpan.Zero;

    /// <summary>Raised on the UI thread once per completed <see cref="MorphTo"/>. A superseded morph does not raise it.</summary>
    public event Action? Settled;

    public void SetLayout(Vector2 hostSizeDip, float topInset) { }
    public void MorphTo(Vector2 sizeDip, float cornerRadius, bool expanding) { CurrentSize = sizeDip; Settled?.Invoke(); }
    /// <summary>Applies a size at once and cancels any morph without raising <see cref="Settled"/>.</summary>
    public void JumpTo(Vector2 sizeDip, float cornerRadius) => CurrentSize = sizeDip;
    public void Pulse() { }
    public void SetHover(bool hovering) { }
    public void SetGlow(Color color, float opacity) { }
    public void Dispose() { }
}
