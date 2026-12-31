using Island.App.Controls;
using Island.Core.Activities;
using Island.Core.Agents;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Island.App.Views.Agents;

/// <summary>
/// A permission request of an agent: first a card, then on request the complete details, and only there the buttons that
/// decide. <see cref="ApprovalReview"/> holds the rules for when they may be used.
/// </summary>
public sealed partial class ApprovalView : IslandView
{
    private const double IconSize = 16, CompactIcon = 14, LineGap = Tokens.S1, BlockGap = Tokens.S3, DetailPadding = Tokens.S3;
    private const double MinDetailHeight = 48;

    private readonly AppServices _services;
    private readonly ApprovalReview _review = new(TimeProvider.System);
    private readonly DispatcherQueueTimer _guard;
    private IslandSize _size = IslandSize.Peek;
    private bool _active;
    private string? _announced;
    private (string? Id, int Pending, bool Reviewing, bool Gone, IslandSize Size, double Scale) _rendered;
    private double _height = 76, _compactWidth = Tokens.CompactMinWidth;

    private Button? _reviewButton, _allow, _deny;
    private ScrollViewer? _details;
    private TextBlock? _hint;

    public ApprovalView(AppServices services)
    {
        _services = services;
        RequestedTheme = ElementTheme.Dark;
        _guard = DispatcherQueue.CreateTimer();
        _guard.IsRepeating = false;
        _guard.Interval = ApprovalReview.Guard + TimeSpan.FromMilliseconds(20);
        _guard.Tick += (_, _) => UpdateButtons();
    }

    private bool ShowsDetails => _review.IsReviewing && _size == IslandSize.Expanded;

    /// <summary>Never a button that decides.</summary>
    public override UIElement? InitialFocus => ShowsDetails ? _details : _reviewButton;

    public override Size PreferredSize(IslandSize size) => size switch
    {
        IslandSize.Dormant => new(Tokens.DormantWidth, Tokens.DormantHeight),
        IslandSize.Compact => new(_compactWidth, Tokens.CompactHeight),
        IslandSize.Peek => new(Tokens.PeekWidth, _height),
        _ => new(Tokens.ExpandedWidth, _height),
    };

    public override void ApplySize(IslandSize size)
    {
        if (_size == IslandSize.Expanded && size != IslandSize.Expanded) EndReview();
        _size = size;
        Refresh();
    }

    public override void Bind(Activity activity) => Refresh();

    public override void Activate()
    {
        _active = true;
        _services.Agents.Changed += OnChanged;
        Refresh();
    }

    public override void Deactivate()
    {
        _active = false;
        _services.Agents.Changed -= OnChanged;
        EndReview();
        _announced = null;
    }

    private void OnChanged() => DispatcherQueue.TryEnqueue(() => { if (_active) Refresh(); });

    private void EndReview()
    {
        _guard.Stop();
        _review.EndReview(_services.Agents.PendingApprovals);
    }

    /// <summary>Rebuilds the content only when it would look different, so that a click or scroll is never interrupted by news.</summary>
    private void Refresh()
    {
        _review.Update(_services.Agents.PendingApprovals);
        var now = (_review.Current?.Id, _review.PendingCount, _review.IsReviewing, _review.IsGone, _size, Ui.TextScale);
        if (now == _rendered && Children.Count > 0) return;
        var before = _rendered;
        _rendered = now;
        // While details are open, only the row of buttons depends on anything but the request itself.
        if (ShowsDetails && _details is not null && before == now with { PendingCount = before.Pending, IsGone = before.Gone })
        {
            UpdateButtons();
            return;
        }

        Children.Clear();
        (_reviewButton, _allow, _deny, _details, _hint) = (null, null, null, null, null);
        var height = _height;
        if (_size is IslandSize.Compact or IslandSize.Dormant) RenderCompact();
        else if (_review.Current is not { } request) RenderEmpty();
        else if (ShowsDetails) RenderDetails(request);
        else RenderCard(request);
        if (height != _height || _size == IslandSize.Compact) InvalidatePreferredSize();
    }

    private void RenderCompact()
    {
        var text = AgentFormat.Summary(_services.Agents.Sessions, _review.PendingCount);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Tokens.S2, Padding = new(Tokens.S3, 0, Tokens.S3, 0) };
        row.Children.Add(Ui.Icon(Icons.Agents, CompactIcon, Tokens.Attention));
        row.Children.Add(Ui.Text(text, color: Tokens.Attention, weight: Tokens.Semibold));
        Children.Add(row);
        var width = 2 * Tokens.S3 + CompactIcon + Tokens.S2 + Ui.MeasureText(text, Tokens.TextBody, Tokens.Semibold).Width;
        _compactWidth = Math.Clamp(Math.Ceiling(width), Tokens.CompactMinWidth, Tokens.CompactMaxWidth);
    }

    private void RenderEmpty()
    {
        var text = Ui.Text("No agent needs your approval", Tokens.TextTitle, weight: Tokens.Semibold);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(text);
        _height = 76;
    }

    // ---- The card

    private void RenderCard(ApprovalRequest request)
    {
        var inset = _size == IslandSize.Peek ? Tokens.PeekInset : Tokens.ExpandedInset;
        var width = (_size == IslandSize.Peek ? Tokens.PeekWidth : Tokens.ExpandedWidth) - 2 * inset;
        const string title = "Agent requires attention";
        var sentence = AgentFormat.Sentence(request);

        var header = Columns(GridLength.Auto, Star(), GridLength.Auto);
        header.ColumnSpacing = Tokens.S2;
        header.Children.Add(Ui.Icon(Icons.Agents, IconSize, Tokens.Attention));
        var heading = Ui.Text(title, Tokens.TextTitle, weight: Tokens.Semibold);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        AutomationProperties.SetName(heading, $"{title}. {Origin(request)}. {sentence}");
        header.Children.Add(heading.At(column: 1));
        header.Children.Add(new Capsule($"{_review.PendingCount} pending", Tokens.Attention).At(column: 2));

        var text = Ui.Text(sentence);
        text.TextWrapping = TextWrapping.Wrap;
        text.MaxLines = 2;
        text.TextReadingOrder = TextReadingOrder.UseFlowDirection;

        var buttons = Columns(Star(), Star());
        buttons.ColumnSpacing = Tokens.S2;
        _reviewButton = Ui.TextButton("Review request", BeginReview);
        buttons.Children.Add(_reviewButton);
        buttons.Children.Add(Ui.TextButton("Open session", () => OpenSession(request)).At(column: 1));
        // The shell opens the panel when the card is tapped; a tap on a button must do only what the button says.
        buttons.Tapped += (_, e) => e.Handled = true;

        var headerHeight = Math.Max(22, Ui.MeasureText(title, Tokens.TextTitle, Tokens.Semibold).Height);
        header.Height = headerHeight;
        var card = Rows(GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto);
        card.Padding = new Thickness(inset, inset - 2, inset, inset);
        var origin = Ui.Text(Origin(request), color: Tokens.TextSecondary);
        origin.Margin = new Thickness(0, LineGap, 0, LineGap);
        buttons.Margin = new Thickness(0, BlockGap, 0, 0);
        card.Children.Add(header);
        card.Children.Add(origin.At(row: 1));
        card.Children.Add(text.At(row: 2));
        card.Children.Add(buttons.At(row: 3));
        Children.Add(card);

        _height = Math.Ceiling(2 * inset - 2 + headerHeight + 2 * LineGap + Ui.MeasureText("X", Tokens.TextBody, Tokens.Regular).Height
            + Ui.MeasureText(sentence, Tokens.TextBody, Tokens.Regular, width, 2).Height + BlockGap + ButtonHeight);
        if (_active && _announced != request.Id)
        {
            _announced = request.Id;
            Ui.Announce(heading);
        }
    }

    private void BeginReview()
    {
        _review.BeginReview();
        if (_size != IslandSize.Expanded)
        {
            _services.Shell.Open(ActivityKind.Approval); // The shell then sets the size and the focus.
            return;
        }
        Refresh();
        FocusLater(() => _details);
    }

    /// <summary>The user answers in the agent, so this request no longer waits here. Codex shows its own prompt only then.</summary>
    private void OpenSession(ApprovalRequest request)
    {
        var name = AgentFormat.Name(request.Provider);
        if (SessionOf(request) is { } session && _services.Shell.FocusAgentHost(session)) _services.Agents.Resolve(request.Id, ApprovalDecision.Defer);
        else _services.Shell.Notify("Window not found", $"Switch to {name} yourself to answer.");
    }

    // ---- The complete request

    private void RenderDetails(ApprovalRequest request)
    {
        const double inset = Tokens.ExpandedInset, width = Tokens.ExpandedWidth - 2 * inset;
        var header = Columns(GridLength.Auto, Star());
        header.ColumnSpacing = Tokens.S2;
        header.Height = Math.Max(Tokens.ControlHeight, Ui.MeasureText("X", Tokens.TextTitle, Tokens.Semibold).Height);
        header.Children.Add(Ui.IconButton(Icons.Back, "Back", Back, 12, Tokens.ControlHeight));
        var title = Ui.Text(request.ToolName, Tokens.TextTitle, weight: Tokens.Semibold);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        header.Children.Add(title.At(column: 1));

        var facts = new StackPanel { Spacing = LineGap };
        double factsHeight = 0;
        void AddFact(string text, global::Windows.UI.Color color)
        {
            facts.Children.Add(AgentParagraph(text, color));
            factsHeight += Ui.MeasureText(text, Tokens.TextCaption, Tokens.Regular, width, int.MaxValue).Height + (facts.Children.Count > 1 ? LineGap : 0);
        }
        AddFact($"As reported by {Origin(request)}", Tokens.TextSecondary);
        // A command means something different in another folder, so this is never shortened.
        if (request.WorkingDirectory is { } folder) AddFact($"In {folder}", Tokens.TextSecondary);
        if (request.IsSecuritySensitive) AddFact("Can have effects that are hard to undo, or contains hidden characters. Read every line.", Tokens.Attention);

        var detail = Detail(request);
        detail.Measure(new Size(width, double.PositiveInfinity));
        var detailHeight = detail.DesiredSize.Height;
        var details = Ui.Scroll(detail);
        details.IsTabStop = true;
        details.UseSystemFocusVisuals = true;
        Ui.FocusRing(details);
        AutomationProperties.SetName(details, "Complete request");
        // The viewer is new for every review, so what it reports can only be about this request.
        details.ViewChanged += (_, _) => CheckRead(details);
        details.SizeChanged += (_, _) => CheckRead(details);
        detail.SizeChanged += (_, _) => DispatcherQueue.TryEnqueue(() => CheckRead(details));
        _details = details;
        var box = new Border
        {
            Child = details, Background = Tokens.Brush(Tokens.Fill), CornerRadius = new CornerRadius(Tokens.InnerRadius),
            BorderBrush = Tokens.Brush(Tokens.Outline), BorderThickness = new Thickness(Tokens.ControlOutlineThickness),
        };

        _hint = Ui.Paragraph(null, Tokens.TextSecondary);
        var buttons = Columns(Star(), Star());
        buttons.ColumnSpacing = Tokens.S2;
        if (request.SupportsDirectDecision)
        {
            _deny = Ui.TextButton("Deny", () => Decide(request, ApprovalDecision.Deny));
            _allow = Ui.TextButton("Allow once", () => Decide(request, ApprovalDecision.Allow));
            buttons.Children.Add(_deny);
            buttons.Children.Add(_allow.At(column: 1));
        }
        else buttons.Children.Add(Ui.TextButton("Open session", () => OpenSession(request)).At(columnSpan: 2));

        var hintHeight = Math.Ceiling(2 * Ui.MeasureText("X", Tokens.TextCaption, Tokens.Regular).Height);
        var root = Rows(GridLength.Auto, GridLength.Auto, Star(), new GridLength(hintHeight + Tokens.S2), GridLength.Auto);
        root.Padding = new Thickness(inset, Tokens.S3, inset, inset);
        facts.Margin = new Thickness(0, Tokens.S1, 0, Tokens.S2);
        root.Children.Add(header);
        root.Children.Add(facts.At(row: 1));
        root.Children.Add(box.At(row: 2));
        root.Children.Add(_hint.At(row: 3));
        root.Children.Add(buttons.At(row: 4));
        Children.Add(root);

        var others = Tokens.S3 + header.Height + Tokens.S1 + factsHeight + Tokens.S2 + hintHeight + Tokens.S2 + ButtonHeight + inset;
        _height = Math.Ceiling(Math.Min(others + Math.Max(detailHeight + 2 * Tokens.ControlOutlineThickness, MinDetailHeight), Tokens.ExpandedMaxHeight));
        UpdateButtons();
    }

    /// <summary>
    /// Names in the interface font, each value in a block of its own with a line at its left edge. No text an agent sends can
    /// leave its block and pass for a name, or for something Island says.
    /// </summary>
    private static StackPanel Detail(ApprovalRequest request)
    {
        var panel = new StackPanel { Padding = new Thickness(DetailPadding), Spacing = Tokens.S1, FlowDirection = FlowDirection.LeftToRight };
        if (request.FullDetail is not { } text)
        {
            panel.Children.Add(Ui.Paragraph($"The request is too large to show here. Review it in {AgentFormat.Name(request.Provider)}."));
            return panel;
        }
        foreach (var (name, value) in AgentText.Fields(text))
        {
            var label = AgentParagraph(name, Tokens.TextSecondary);
            label.FontWeight = Tokens.Semibold;
            if (panel.Children.Count > 0) label.Margin = new Thickness(0, Tokens.S2, 0, 0);
            panel.Children.Add(label);
            var block = AgentParagraph(value, Tokens.TextPrimary);
            block.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            panel.Children.Add(new Border
            {
                Child = block, Padding = new Thickness(Tokens.S2, 0, 0, 0),
                BorderBrush = Tokens.Brush(Tokens.Outline), BorderThickness = new Thickness(2, 0, 0, 0),
            });
        }
        return panel;
    }

    /// <summary>Text from an agent. Always left to right: Windows would otherwise reorder a line that contains right-to-left letters.</summary>
    private static TextBlock AgentParagraph(string text, global::Windows.UI.Color color)
    {
        var block = Ui.Paragraph(text, color);
        block.TextTrimming = TextTrimming.None;
        block.FlowDirection = FlowDirection.LeftToRight;
        block.TextReadingOrder = TextReadingOrder.UseFlowDirection;
        return block;
    }

    private void CheckRead(ScrollViewer details)
    {
        if (details != _details || !_active || details.ViewportHeight <= 0 || details.ExtentHeight <= 0
            || details.VerticalOffset + details.ViewportHeight < details.ExtentHeight - 1) return;
        _review.MarkRead();
        if (!_review.CanAllow && !_guard.IsRunning) _guard.Start();
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        if (_hint is null || _review.Current is not { } request) return;
        SetEnabled(_deny, _review.CanDeny);
        SetEnabled(_allow, _review.CanAllow);
        var name = AgentFormat.Name(request.Provider);
        var hint = _review.IsGone ? $"No longer waiting: it was answered in {name} or has expired."
            : !request.SupportsDirectDecision ? $"This request can only be answered in {name}."
            : _review.HasRead ? "Allowing applies to this request only."
            : "Scroll to the end to allow.";
        if (_hint.Text == hint) return;
        _hint.Text = hint;
        if (_review.IsGone) Ui.Announce(_hint);
    }

    private static void SetEnabled(Button? button, bool enabled)
    {
        if (button is not null) button.IsEnabled = enabled;
    }

    /// <summary>The only place that answers for the user, and only from a click on one of the two buttons.</summary>
    private void Decide(ApprovalRequest request, ApprovalDecision decision)
    {
        var permitted = decision == ApprovalDecision.Allow ? _review.CanAllow : _review.CanDeny;
        if (!permitted || _review.Current?.Id != request.Id) return;
        if (_services.Agents.Resolve(request.Id, decision)) Back();
        else Refresh(); // Answered elsewhere a moment ago; the text above the buttons says so.
    }

    /// <summary>To the card of the next request, or of the same one. Closes the panel when none is left.</summary>
    private void Back()
    {
        EndReview();
        Refresh();
        if (_review.Current is null) _services.Shell.Close();
        else FocusLater(() => _reviewButton);
    }

    /// <summary>Once the new content is loaded; without this the focus would fall on whatever comes next in tab order.</summary>
    private void FocusLater(Func<Control?> target) =>
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => target()?.Focus(FocusState.Programmatic));

    // ---- Building blocks

    private AgentSession? SessionOf(ApprovalRequest r) =>
        _services.Agents.Sessions.FirstOrDefault(s => s.Provider == r.Provider && s.SessionId == r.SessionId);

    private string Origin(ApprovalRequest r) =>
        SessionOf(r) is { } session ? $"{AgentFormat.Name(r.Provider)} · {session.ProjectName}" : AgentFormat.Name(r.Provider);

    private static double ButtonHeight => Math.Max(Tokens.ControlHeight, Math.Ceiling(Ui.MeasureText("X", Tokens.TextBody, Tokens.Semibold).Height) + Tokens.S2);

    private static Grid Columns(params ReadOnlySpan<GridLength> widths)
    {
        var grid = new Grid();
        foreach (var width in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    private static Grid Rows(params ReadOnlySpan<GridLength> heights)
    {
        var grid = new Grid();
        foreach (var height in heights) grid.RowDefinitions.Add(new RowDefinition { Height = height });
        return grid;
    }

    private static GridLength Star() => new(1, GridUnitType.Star);
}
