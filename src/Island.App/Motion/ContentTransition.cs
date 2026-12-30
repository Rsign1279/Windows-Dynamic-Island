using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Island.App.Motion;

/// <summary>Cross-fades the island's content. The newest view always wins; nothing is queued.</summary>
public sealed partial class ContentTransition(Panel host) : IDisposable
{
    public FrameworkElement? Current { get; private set; }

    /// <summary>Raised once when a view has completely left the screen: deactivate it here.</summary>
    public event Action<FrameworkElement>? Exited;

    /// <summary>Shows a view, or nothing. A view that is still leaving is brought back from where it is.</summary>
    public void Show(FrameworkElement? incoming)
    {
        if (incoming == Current) return;
        var old = Current;
        host.Children.Clear();
        if (incoming is not null) host.Children.Add(incoming);
        Current = incoming;
        if (old is not null) Exited?.Invoke(old);
    }

    public void Dispose() { }
}
