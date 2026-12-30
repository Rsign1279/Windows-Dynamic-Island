using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Windows.System;

namespace Island.App.Controls;

/// <summary>
/// One choice out of a few, all visible, side by side or as a list. Used instead of a drop-down, whose popup would
/// open outside the clipped island window. One tab stop; arrow keys, Home and End move the selection.
/// </summary>
public sealed partial class SegmentedPicker : Grid
{
    private readonly List<RadioButton> _segments = [];
    private readonly List<TextBlock> _labels = [];
    private readonly Action<int> _changed;
    private int _selected;

    /// <param name="selected">Index, or -1 when the stored value matches no option.</param>
    public SegmentedPicker(string name, IReadOnlyList<string> options, int selected, Action<int> changed, bool vertical = false)
    {
        _changed = changed;
        _selected = selected;
        vertical |= Ui.TextScale > 1.3; // large text does not fit side by side
        AutomationProperties.SetName(this, name);
        Background = Tokens.Brush(Tokens.Fill);
        BorderBrush = Tokens.Brush(Tokens.Outline);
        BorderThickness = new Thickness(Tokens.ControlOutlineThickness);
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(2);
        ColumnSpacing = RowSpacing = 2;
        var template = Template();
        for (var i = 0; i < options.Count; i++)
        {
            if (vertical) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            else ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var segment = Segment(options[i], i, vertical, template);
            segment.IsTabStop = i == Math.Max(selected, 0);
            segment.IsChecked = i == selected;
            _segments.Add(segment);
            Children.Add(segment.At(vertical ? i : 0, vertical ? 0 : i));
            Paint(i, false);
        }
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private RadioButton Segment(string text, int index, bool vertical, ControlTemplate template)
    {
        var label = Ui.Text(text, Tokens.TextBody, weight: Tokens.Semibold);
        _labels.Add(label);
        var segment = new RadioButton
        {
            Content = label, Template = template, MinWidth = 0, MinHeight = 28,
            Padding = new Thickness(vertical ? 10 : 4, 4, vertical ? 10 : 4, 4),
            CornerRadius = new CornerRadius(8), // concentric with the container: 10 - 2
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = vertical ? HorizontalAlignment.Left : HorizontalAlignment.Center,
        };
        AutomationProperties.SetName(segment, text);
        Ui.FocusRing(segment);
        segment.FocusVisualSecondaryThickness = new Thickness(2); // the ring must also show on the white selected segment
        segment.PointerEntered += (_, _) => Paint(index, true);
        segment.PointerExited += (_, _) => Paint(index, false);
        segment.Checked += (_, _) => Select(index);
        return segment;
    }

    private void Select(int index)
    {
        if (index == _selected) return;
        var previous = Math.Max(_selected, 0);
        _selected = index;
        _segments[previous].IsTabStop = false;
        _segments[index].IsTabStop = true;
        Paint(previous, false);
        Paint(index, false);
        _changed(index);
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var last = _segments.Count - 1;
        var current = Math.Max(_selected, 0);
        int? target = e.Key switch
        {
            VirtualKey.Left or VirtualKey.Up => current == 0 ? last : current - 1,
            VirtualKey.Right or VirtualKey.Down => current == last ? 0 : current + 1,
            VirtualKey.Home => 0,
            VirtualKey.End => last,
            _ => null,
        };
        if (target is not { } index) return;
        e.Handled = true;
        _segments[index].IsTabStop = true; // a control that is not a tab stop cannot take focus
        _segments[index].IsChecked = true;
        _segments[index].Focus(FocusState.Keyboard);
    }

    private void Paint(int index, bool hover)
    {
        var on = index == _selected;
        _segments[index].Background = Tokens.Brush(on ? Tokens.Selected : hover ? Tokens.FillHover : Tokens.Fill);
        _labels[index].Foreground = Tokens.Brush(on ? Tokens.OnSelected : Tokens.TextPrimary);
    }

    private static ControlTemplate Template() => (ControlTemplate)XamlReader.Load("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="RadioButton">
          <Grid Background="{TemplateBinding Background}" CornerRadius="{TemplateBinding CornerRadius}" Padding="{TemplateBinding Padding}">
            <ContentPresenter Content="{TemplateBinding Content}" VerticalAlignment="Center"
                              HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" />
          </Grid>
        </ControlTemplate>
        """);

    protected override AutomationPeer OnCreateAutomationPeer() => new GroupPeer(this);
}

/// <summary>Panels have no automation peer in WinUI, so without this a name set on one is never read out.</summary>
public sealed partial class GroupPeer(FrameworkElement owner) : FrameworkElementAutomationPeer(owner)
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
}
