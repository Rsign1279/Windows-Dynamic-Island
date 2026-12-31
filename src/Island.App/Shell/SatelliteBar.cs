using Island.App.Controls;
using Island.App.Motion;
using Island.Core.Activities;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Island.App.Shell;

/// <summary>Small round pills beside the island for activities that are ongoing but not in front.</summary>
internal sealed partial class SatelliteBar : Canvas
{
    public const double Gap = 8, Diameter = Tokens.CompactHeight;
    private readonly Dictionary<ActivityKind, Button> _buttons = [];
    private IReadOnlyList<Activity> _shown = [];
    private double _x = double.NaN;

    public event Action<Activity>? Clicked;

    public IEnumerable<RegionShape> Shapes => _shown.Select((_, i) => new RegionShape(_x + i * (Diameter + Gap), OverlayWindow.TopInset, Diameter, Diameter, Diameter / 2));

    /// <summary>Lines the pills up to the right of the island's resting edge; existing ones glide there.</summary>
    public void Update(IReadOnlyList<Activity> satellites, double islandWidth)
    {
        var x = OverlayWindow.CanvasWidth / 2 + islandWidth / 2 + Gap;
        if (x == _x && satellites.SequenceEqual(_shown)) return;
        var before = _shown.Select(a => a.Kind).ToHashSet();
        var staying = satellites.Where(a => before.Contains(a.Kind)).Select(a => (FrameworkElement)_buttons[a.Kind]).ToList();
        LayoutMotion.Animate(this, staying, () =>
        {
            (_shown, _x) = (satellites, x);
            foreach (var gone in Children.OfType<Button>().Where(b => satellites.All(a => _buttons.GetValueOrDefault(a.Kind) != b)).ToList()) Children.Remove(gone);
            for (var i = 0; i < satellites.Count; i++)
            {
                var button = GetButton(satellites[i]);
                if (button.Parent is null) Children.Add(button);
                SetLeft(button, x + i * (Diameter + Gap));
                SetTop(button, OverlayWindow.TopInset);
            }
        });
        EntranceMotion.Play([.. satellites.Where(a => !before.Contains(a.Kind)).Select(a => _buttons[a.Kind])]);
    }

    /// <summary>Forgets the pills, so that the next update makes new ones in the current colors.</summary>
    public void Rebuild()
    {
        Children.Clear();
        _buttons.Clear();
        (_shown, _x) = ([], double.NaN);
    }

    private Button GetButton(Activity a)
    {
        var (glyph, name) = Describe(a.Kind);
        var label = a.Kind is ActivityKind.Agents ? a.Title : name;
        if (!_buttons.TryGetValue(a.Kind, out var button))
        {
            button = Ui.IconButton(glyph, name, () => { if (_shown.FirstOrDefault(s => s.Kind == a.Kind) is { } current) Clicked?.Invoke(current); }, 15, Diameter);
            Ui.Style(button, Tokens.Surface);
            if (a.Kind == ActivityKind.Approval) button.Content = Ui.Icon(glyph, 15, Tokens.Attention);
            _buttons[a.Kind] = HoverMotion.Attach(button);
        }
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
        return button;
    }

    private static (string Glyph, string Name) Describe(ActivityKind kind) => kind switch
    {
        ActivityKind.Media => ("\uE8D6", "Now playing"),
        ActivityKind.Agents => ("\uE99A", "Agents"),
        ActivityKind.Approval => ("\uE7BA", "An agent needs your approval"),
        ActivityKind.FileShelf => ("\uE8B7", "Files"),
        ActivityKind.Home => ("\uE80F", "Home"),
        _ => ("\uEA8F", "Notification"),
    };
}
