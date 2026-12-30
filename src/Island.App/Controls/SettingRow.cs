using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Island.App.Controls;

/// <summary>Title and optional description on the left, one control on the right.</summary>
public sealed partial class SettingRow : Grid
{
    private readonly TextBlock _description = Ui.Paragraph(null);

    public SettingRow(string title, string? description = null, FrameworkElement? control = null)
    {
        MinHeight = 40;
        ColumnSpacing = Tokens.S4;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleText = Ui.Text(title);
        titleText.TextWrapping = TextWrapping.Wrap;
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(titleText);
        text.Children.Add(_description);
        Children.Add(text);
        Description = description;

        if (control is null) return;
        control.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(control.At(column: 1));
        if (control is not Control) return;
        // The control reads out both lines itself, so they are not separate stops for a screen reader.
        if (string.IsNullOrEmpty(AutomationProperties.GetName(control))) AutomationProperties.SetName(control, title);
        AutomationProperties.SetHelpText(control, description ?? "");
        AutomationProperties.SetAccessibilityView(titleText, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(_description, AccessibilityView.Raw);
    }

    public string? Description
    {
        set
        {
            _description.Text = value ?? "";
            _description.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
