using Island.App.Controls;
using Island.Core.Activities;
using Island.Core.Agents;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.UI;

namespace Island.App.Views.Notification;

/// <summary>A short message with an icon for its severity, which follows from the activity.</summary>
public sealed partial class NotificationView : IslandView
{
    private const double Icon = 20;
    private const double TextWidth = Tokens.PeekWidth - 2 * (Tokens.PeekInset + 2) - Icon - Tokens.S3;
    private const double MinPeekHeight = 64;
    private const int DetailLines = 3;

    private readonly ContentPresenter _icon = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = Ui.Text(null, Tokens.TextBody, weight: Tokens.Semibold);
    private readonly TextBlock _detail = Ui.Paragraph(null, maxLines: DetailLines);
    private readonly StackPanel _text = new() { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
    private string _announced = "";
    private bool _active, _compact;
    private Activity? _bound;
    private double _peekHeight = MinPeekHeight, _compactWidth = Tokens.CompactMinWidth;

    public NotificationView(AppServices services)
    {
        _ = services; // nothing to ask for: everything shown comes from the activity
        RequestedTheme = ElementTheme.Dark;
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnSpacing = Tokens.S3;
        _title.TextWrapping = TextWrapping.Wrap;
        _title.MaxLines = 2;
        // The title carries both lines for screen readers, so the message is one announcement.
        AutomationProperties.SetAccessibilityView(_detail, AccessibilityView.Raw);
        _text.Children.Add(_title);
        _text.Children.Add(_detail);
        Children.Add(_icon);
        Children.Add(_text.At(column: 1));
        ApplySize(IslandSize.Peek);
    }

    public override Size PreferredSize(IslandSize size) => size is IslandSize.Compact or IslandSize.Dormant
        ? new Size(_compactWidth, Tokens.CompactHeight)
        : new Size(Tokens.PeekWidth, _peekHeight);

    public override void ApplySize(IslandSize size)
    {
        var compact = _compact = size is IslandSize.Compact or IslandSize.Dormant;
        Padding = compact ? new Thickness(Tokens.S2, 0, Tokens.S3, 0) : new Thickness(Tokens.PeekInset + 2, Tokens.S3, Tokens.PeekInset + 2, Tokens.S3);
        ShowDetail();
        _title.MaxLines = compact ? 1 : 2;
    }

    public override void Bind(Activity activity)
    {
        if (activity == _bound) return; // the shell binds on every presentation change
        _bound = activity;
        var (glyph, color, severity) = Severity(activity);
        _icon.Content = Ui.Icon(glyph, Icon, color);
        _title.Text = activity.Title;
        _detail.Text = activity.Detail ?? "";
        ShowDetail();
        AutomationProperties.SetName(_title, string.Join(". ", new[] { severity, activity.Title, activity.Detail }.Where(s => !string.IsNullOrEmpty(s))));

        var title = Ui.MeasureText(activity.Title, Tokens.TextBody, Tokens.Semibold, TextWidth, 2);
        var detail = _detail.Text.Length == 0 ? 0 : 2 + Ui.MeasureText(_detail.Text, Tokens.TextCaption, Tokens.Regular, TextWidth, DetailLines).Height;
        _peekHeight = Math.Max(MinPeekHeight, Math.Ceiling(title.Height + detail + 2 * Tokens.S3));
        _compactWidth = Math.Clamp(Math.Ceiling(Ui.MeasureText(activity.Title, Tokens.TextBody, Tokens.Semibold).Width) + Tokens.S2 + Icon + 2 * Tokens.S3,
            Tokens.CompactMinWidth, Tokens.CompactMaxWidth);
        InvalidatePreferredSize();
        if (_active) Announce();
    }

    public override void Activate()
    {
        _active = true;
        Announce();
    }

    public override void Deactivate()
    {
        _active = false;
        _announced = ""; // the same message shown again is news again
    }

    private void ShowDetail() => _detail.Visibility = _compact || _detail.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    private void Announce()
    {
        var name = AutomationProperties.GetName(_title);
        if (name == _announced) return;
        _announced = name;
        Ui.Announce(_title);
    }

    // Severity is spoken only when it is not obvious from the text.
    private static (string Glyph, Color Color, string? Spoken) Severity(Activity activity) => activity.Priority switch
    {
        ActivityPriority.Failure => (Icons.Error, Tokens.Danger, "Error"),
        ActivityPriority.UsageWarning or ActivityPriority.Question or ActivityPriority.Approval => (Icons.Warning, Tokens.Attention, "Attention"),
        // The shell posts its own messages, which can be about a failure, with this priority too.
        ActivityPriority.Completion when activity.Payload is AgentSession => (Icons.Success, Tokens.Success, null),
        _ => (Icons.Info, Tokens.Info, null),
    };
}
