using Island.App.Controls;
using Island.Core.Activities;
using Island.Core.Agents;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Color = Windows.UI.Color;

namespace Island.App.Views.Agents;

/// <summary>What the coding agents on this PC are doing: one line when compact, all sessions by project when expanded.</summary>
public sealed partial class AgentsView : IslandView
{
    private const double CompactIcon = 14, HeaderHeight = 32, Edge = Tokens.S3, RowInset = Tokens.S2, RowPadding = Tokens.S2, LineGap = 2, DotSize = 8;

    private readonly AppServices _services;
    private readonly DispatcherQueueTimer _clock;
    private readonly Dictionary<(AgentProvider, string), SessionRow> _rows = [];
    private IslandSize _size = IslandSize.Compact;
    private bool _active, _refreshQueued;
    private string? _layout;
    private string? _summary;
    private double _height = 128, _compactWidth = Tokens.CompactMinWidth;
    private Button? _first;

    public AgentsView(AppServices services)
    {
        _services = services;
        RequestedTheme = ElementTheme.Dark;
        _clock = DispatcherQueue.CreateTimer();
        _clock.Tick += (_, _) => UpdateRows();
    }

    private bool IsList => _size is IslandSize.Expanded or IslandSize.Peek;

    public override UIElement? InitialFocus => _first;

    public override Size PreferredSize(IslandSize size) => size switch
    {
        IslandSize.Dormant => new(Tokens.DormantWidth, Tokens.DormantHeight),
        IslandSize.Compact => new(_compactWidth, Tokens.CompactHeight),
        _ => new(Tokens.ExpandedWidth, _height),
    };

    public override void ApplySize(IslandSize size)
    {
        _size = size;
        if (!_active) return; // Activate builds the content
        (_layout, _summary) = (null, null);
        Refresh();
    }

    public override void Activate()
    {
        _active = true;
        _compactWidth = Tokens.CompactMinWidth;
        _services.Agents.Changed += OnChanged;
        (_layout, _summary) = (null, null);
        Refresh();
    }

    public override void Deactivate()
    {
        _active = false;
        _services.Agents.Changed -= OnChanged;
        _clock.Stop();
    }

    /// <summary>Agents report several events per second; one refresh covers all that arrive before it runs.</summary>
    private void OnChanged()
    {
        if (Interlocked.Exchange(ref _refreshQueued, true)) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            Volatile.Write(ref _refreshQueued, false);
            if (_active) Refresh();
        });
    }

    private void Refresh()
    {
        if (IsList) RefreshList(); else RefreshCompact();
    }

    // ---- Compact

    private void RefreshCompact()
    {
        _clock.Stop();
        var pending = _services.Agents.PendingApprovals.Count;
        var text = AgentFormat.Summary(_services.Agents.Sessions, pending);
        if (text == _summary) return;
        _summary = text;
        var attention = pending > 0 || _services.Agents.Sessions.Any(s => AgentFormat.NeedsUser(s.State));
        var row = Columns(GridLength.Auto, Star());
        row.ColumnSpacing = Tokens.S2;
        row.Padding = new Thickness(Tokens.S3, 0, Tokens.S3, 0);
        row.Children.Add(Ui.Icon(Icons.Agents, CompactIcon, attention ? Tokens.Attention : Tokens.TextPrimary));
        row.Children.Add(Ui.Text(text, color: attention ? Tokens.Attention : null, weight: Tokens.Semibold).At(column: 1));
        Children.Clear();
        Children.Add(row);

        // Only ever wider while on screen: the text changes with every tool, and the island must not twitch along.
        var width = Math.Ceiling(2 * Tokens.S3 + CompactIcon + Tokens.S2 + Ui.MeasureText(text, Tokens.TextBody, Tokens.Semibold).Width);
        width = Math.Clamp(width, _compactWidth, Tokens.CompactMaxWidth);
        if (width == _compactWidth) return;
        _compactWidth = width;
        InvalidatePreferredSize();
    }

    // ---- List

    private void RefreshList()
    {
        // A fixed order: a session must not move away from the pointer because its state changed.
        var sessions = _services.Agents.Sessions
            .OrderBy(s => s.ProjectName, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Provider).ThenBy(s => s.SessionId, StringComparer.Ordinal).ToList();
        var pending = _services.Agents.PendingApprovals.Count;
        var layout = string.Join('\n', sessions.Select(s => $"{s.ProjectName}\t{s.Provider}\t{s.SessionId}\t{AgentFormat.Usage(s) is not null}")
            .Prepend($"{pending} {Ui.TextScale}"));
        if (layout != _layout)
        {
            _layout = layout;
            BuildList(sessions, pending);
        }
        foreach (var s in sessions) _rows[(s.Provider, s.SessionId)].Session = s;
        UpdateRows();
        _clock.Interval = sessions.Any(s => AgentFormat.IsActive(s.State)) ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(30);
        if (!_active || sessions.Count == 0) _clock.Stop();
        else if (!_clock.IsRunning) _clock.Start();
    }

    private void UpdateRows()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var row in _rows.Values) row.Update(now);
    }

    private void BuildList(List<AgentSession> sessions, int pending)
    {
        var focused = _rows.FirstOrDefault(r => r.Value.Button.FocusState != FocusState.Unfocused);
        Children.Clear();
        _rows.Clear();
        _first = null;

        var body = LineHeight(Tokens.TextBody);
        var caption = LineHeight(Tokens.TextCaption);
        var list = new StackPanel { Margin = new Thickness(0, 0, Edge - Tokens.S1, 0) };
        double height = 0;
        void Add(FrameworkElement element, double h)
        {
            element.Height = h;
            list.Children.Add(element);
            height += h;
        }

        if (pending > 0)
        {
            _first = Ui.TextButton(pending == 1 ? "Review request" : $"Review {pending} requests", () => _services.Shell.Open(ActivityKind.Approval), Tokens.Attention);
            _first.Margin = new Thickness(RowInset, 0, RowInset, Tokens.S2);
            Add(_first, Math.Max(Tokens.ControlHeight, body + Tokens.S2) + Tokens.S2);
        }
        foreach (var project in sessions.GroupBy(s => s.ProjectName, StringComparer.OrdinalIgnoreCase))
        {
            var heading = Ui.SectionHeader(project.Key);
            heading.Margin = new Thickness(RowInset, 0, 0, 0);
            Add(heading, caption + Tokens.S2);
            foreach (var session in project)
            {
                var lines = AgentFormat.Usage(session) is null ? 1 : 2;
                var row = new SessionRow(session, () => Open(session.Provider, session.SessionId));
                _rows[(session.Provider, session.SessionId)] = row;
                _first ??= row.Button;
                Add(row.Button, 2 * RowPadding + body + lines * (LineGap + caption));
            }
        }
        if (sessions.Count == 0)
        {
            const string help = "Sessions appear here once you connect Claude Code, Codex or Gemini CLI in Settings.";
            var text = Ui.Paragraph(help);
            text.Margin = new Thickness(RowInset, 0, RowInset, Tokens.S2);
            text.VerticalAlignment = VerticalAlignment.Top;
            Add(text, Ui.MeasureText(help, Tokens.TextCaption, Tokens.Regular, Tokens.ExpandedWidth - 2 * Tokens.ExpandedInset - Edge, 4).Height + Tokens.S2);
            _first ??= Ui.TextButton("Open settings", () => _services.Shell.Open(ActivityKind.Settings));
            if (_first.Parent is null)
            {
                _first.Margin = new Thickness(RowInset, 0, RowInset, 0);
                Add(_first, Math.Max(Tokens.ControlHeight, body + Tokens.S2));
            }
        }

        var title = Ui.Text(sessions.Count == 0 ? "No agent sessions" : "Agents", Tokens.TextTitle, weight: Tokens.Semibold);
        title.Margin = new Thickness(RowInset, 0, 0, 0);
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        var headerHeight = Math.Max(HeaderHeight, LineHeight(Tokens.TextTitle));
        var root = new Grid { Padding = new Thickness(Edge, Tokens.S3, Tokens.S1, Tokens.S4), RowSpacing = Tokens.S1 };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(headerHeight) });
        root.RowDefinitions.Add(new RowDefinition { Height = Star() });
        root.Children.Add(title);
        root.Children.Add(Ui.Scroll(list).At(row: 1));
        Children.Add(root);

        if (_rows.TryGetValue(focused.Key, out var again) && focused.Value is not null)
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => again.Button.Focus(FocusState.Programmatic));

        height = Math.Ceiling(Math.Min(Tokens.S3 + headerHeight + Tokens.S1 + height + Tokens.S4, Tokens.ExpandedMaxHeight));
        if (height == _height) return;
        _height = height;
        InvalidatePreferredSize();
    }

    private void Open(AgentProvider provider, string id)
    {
        if (_services.Agents.PendingApprovals.Any(p => p.Provider == provider && p.SessionId == id))
            _services.Shell.Open(ActivityKind.Approval);
        else if (_services.Agents.Sessions.FirstOrDefault(s => s.Provider == provider && s.SessionId == id) is not { } session
            || !_services.Shell.FocusAgentHost(session))
            _services.Shell.Notify("Window not found", $"The window of this {AgentFormat.Name(provider)} session could not be opened.");
    }

    /// <summary>One session. Updated in place, so hover, focus and the scroll position survive the many events.</summary>
    private sealed class SessionRow
    {
        private readonly TextBlock _title = Ui.Text(null, weight: Tokens.Semibold);
        private readonly TextBlock _status = Ui.Text(null, Tokens.TextCaption, Tokens.TextSecondary);
        private readonly TextBlock _usage = Ui.Number(null, Tokens.TextCaption, Tokens.TextTertiary);
        private readonly TextBlock _time = Ui.Number(null);
        private readonly Ellipse _dot = new() { Width = DotSize, Height = DotSize };
        private AgentState? _shownState;

        public AgentSession Session { get; set; }
        public Button Button { get; }

        public SessionRow(AgentSession session, Action onClick)
        {
            Session = session;
            var text = new StackPanel { Spacing = LineGap, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(_title);
            text.Children.Add(_status);
            if (AgentFormat.Usage(session) is not null) text.Children.Add(_usage);
            var row = Columns(GridLength.Auto, Star(), GridLength.Auto);
            row.ColumnSpacing = Tokens.S3;
            row.Children.Add(_dot);
            row.Children.Add(text.At(column: 1));
            row.Children.Add(_time.At(column: 2));
            Button = new Button
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                CornerRadius = new CornerRadius(Tokens.InnerRadius),
            };
            Ui.Style(Button, Color.FromArgb(0, 0, 0, 0));
            Button.Padding = new Thickness(RowInset, 0, RowInset, 0);
            Button.Click += (_, _) => onClick();
        }

        public void Update(DateTimeOffset now)
        {
            var s = Session;
            var name = AgentFormat.Name(s.Provider);
            var status = s.Task is null ? AgentFormat.Status(s) : $"{name} · {AgentFormat.Status(s)}";
            var changed = Set(_title, s.Task ?? name) | Set(_status, status) | Set(_usage, AgentFormat.Usage(s) ?? "");
            Set(_time, AgentFormat.Time(s, now));
            if (changed) AutomationProperties.SetName(Button, $"{s.Task ?? name}. {status}. {_usage.Text}");
            if (_shownState == s.State) return;
            _shownState = s.State;
            var color = StateColor(s.State);
            _dot.Fill = Tokens.Brush(color);
            _status.Foreground = Tokens.Brush(AgentFormat.NeedsUser(s.State) || s.State is AgentState.Failed or AgentState.Blocked ? color : Tokens.TextSecondary);
        }

        private static bool Set(TextBlock block, string text)
        {
            if (block.Text == text) return false;
            block.Text = text;
            return true;
        }

        private static Color StateColor(AgentState state) => state switch
        {
            AgentState.WaitingForInput or AgentState.ApprovalRequired => Tokens.Attention,
            AgentState.Failed or AgentState.Blocked => Tokens.Danger,
            AgentState.Completed => Tokens.Success,
            _ when AgentFormat.IsActive(state) => Tokens.Info,
            _ => Tokens.TextTertiary,
        };
    }

    // ---- Building blocks

    private static double LineHeight(double size) => Math.Ceiling(Ui.MeasureText("X", size, Tokens.Regular).Height);

    private static Grid Columns(params ReadOnlySpan<GridLength> widths)
    {
        var grid = new Grid();
        foreach (var width in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    private static GridLength Star() => new(1, GridUnitType.Star);
}
