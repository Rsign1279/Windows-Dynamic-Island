using Island.App.Controls;
using Island.App.Views.Launcher;
using Island.App.Views.Shelf;
using Island.Core.Activities;
using Island.Core.Clipboard;
using Island.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.System;

namespace Island.App.Views.Clipboard;

/// <summary>Searchable clipboard history. Enter or a click puts an item back on the clipboard and closes the panel.</summary>
public sealed partial class ClipboardView : IslandView
{
    private const string Hint = "Enter copies  ·  Del removes  ·  Ctrl+P pins";
    private const int MinRows = 3, MaxRows = 6;

    private readonly AppServices _services;
    private readonly SearchList<ClipItem> _search;
    private readonly TextBlock _empty = Ui.Text(null, Tokens.TextBody, Tokens.TextTertiary);
    private readonly Button _pause;
    private readonly Footer _footer = new();
    private int _version, _rows = MinRows;
    private bool _active;

    public ClipboardView(AppServices services)
    {
        _services = services;
        RequestedTheme = ElementTheme.Dark;
        Padding = new Thickness(PanelUi.Padding, Tokens.S4, PanelUi.Padding, Tokens.S2);
        RowSpacing = Tokens.S2;
        RowDefinitions.Add(new() { Height = new GridLength(28) });
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new() { Height = GridLength.Auto });

        _pause = Ui.IconButton("\uE769", "Pause recording", TogglePause, 14, 28);
        var header = new Grid();
        header.Children.Add(Ui.Text("Clipboard", Tokens.TextTitle, weight: Tokens.Semibold));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = Tokens.S1 };
        buttons.Children.Add(_pause);
        buttons.Children.Add(Ui.IconButton("\uE74D", "Clear history", AskClear, 14, 28));
        header.Children.Add(buttons);

        _search = new("Search clipboard", "Clipboard history", CreateRow, BindRow, i => i.Id)
        {
            ItemKey = OnItemKey,
            Menu = (item, target, at) => PanelUi.ShowMenu(target, at, services.Shell,
                ("\uE8C8", "Copy", () => Copy(item)),
                (item.Pinned ? "\uE77A" : "\uE718", item.Pinned ? "Unpin" : "Pin", () => TogglePin(item)),
                ("\uE74D", "Delete", () => Task.Run(() => services.Clipboard.Delete(item.Id)))),
        };
        _search.Invoked += Copy;
        _search.QueryChanged += () => Refresh(resetHighlight: true);
        _footer.Dismissed += () =>
        {
            ShowStatus();
            _search.Box.Focus(FocusState.Programmatic);
        };
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.TextWrapping = TextWrapping.Wrap;
        _empty.TextAlignment = TextAlignment.Center;

        Children.Add(header);
        Children.Add(_search.BoxHost.At(1));
        Children.Add(_search.List.At(2));
        Children.Add(_empty.At(2));
        Children.Add(_footer.At(3));
    }

    public override UIElement InitialFocus => _search.Box;

    public override Size PreferredSize(IslandSize size) =>
        new(PanelUi.Width, Tokens.S4 + 28 + 36 + _rows * ItemRow.RowHeight + PanelUi.FooterHeight + 3 * Tokens.S2 + Tokens.S2);

    public override void ApplySize(IslandSize size) { } // only shown expanded

    public override void Activate()
    {
        _active = true;
        _services.Clipboard.Changed += OnChanged;
        _services.Settings.Changed += OnSettingsChanged;
        _search.Box.Text = "";
        ShowStatus();
        Refresh(resetHighlight: true);
    }

    public override void Deactivate()
    {
        _active = false;
        _services.Clipboard.Changed -= OnChanged;
        _services.Settings.Changed -= OnSettingsChanged;
        _search.Show([], resetHighlight: true); // so old content cannot flash when the panel opens again
        _footer.Cancel();
    }

    private void OnChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_active) return;
        ShowStatus();
        Refresh(resetHighlight: false);
    });

    private void OnSettingsChanged(IslandSettings before, IslandSettings after)
    {
        if (before.ClipboardEnabled != after.ClipboardEnabled) OnChanged();
    }

    private async void Refresh(bool resetHighlight)
    {
        var version = ++_version;
        var query = _search.Box.Text;
        var items = await Task.Run(() => _services.Clipboard.Search(query)); // the first call opens the database
        if (version != _version || !_active) return;
        _search.Show(items, resetHighlight);
        _empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _empty.Text = query.Trim().Length > 0 ? "No matches"
            : _services.Settings.Current.ClipboardEnabled ? "Text, images and files you copy appear here."
            : "Clipboard history is turned off in Settings.";
        if (query.Length > 0) return; // the panel does not change height while typing
        var rows = Math.Clamp(items.Count, MinRows, MaxRows);
        if (rows == _rows) return;
        _rows = rows;
        InvalidatePreferredSize();
    }

    private void ShowStatus()
    {
        var paused = _services.Clipboard.IsPaused;
        ((FontIcon)_pause.Content).Glyph = paused ? "\uE768" : "\uE769";
        var label = paused ? "Resume recording" : "Pause recording";
        AutomationProperties.SetName(_pause, label);
        ToolTipService.SetToolTip(_pause, label);
        _footer.Show(paused ? "Paused. New copies are not recorded." : Hint);
    }

    private ItemRow CreateRow()
    {
        var row = new ItemRow();
        row.AddAction("\uE718", "Pin", () => { if (row.Item is ClipItem item) TogglePin(item); });
        row.AddAction("\uE74D", "Delete", () => { if (row.Item is ClipItem item) Delete(item); });
        return row;
    }

    private string BindRow(ItemRow row, ClipItem item)
    {
        var (glyph, kind) = item.Kind switch
        {
            ClipKind.Url => ("\uE71B", "Link"),
            ClipKind.Image => ("\uE8B9", "Image"),
            ClipKind.Files => ("\uE8B7", "Files"),
            _ => ("\uE8A5", "Text"),
        };
        row.Title.Text = item.Preview;
        row.Caption.Text = string.Join("  ·  ", new[] { kind, Age(DateTimeOffset.Now - item.CopiedAt), Path.GetFileNameWithoutExtension(item.SourceApp) }
            .Where(s => !string.IsNullOrEmpty(s)));
        row.Badge.Visibility = item.Pinned ? Visibility.Visible : Visibility.Collapsed;
        var pin = (Button)row.Actions.Children[0];
        ((FontIcon)pin.Content).Glyph = item.Pinned ? "\uE77A" : "\uE718";
        AutomationProperties.SetName(pin, item.Pinned ? "Unpin" : "Pin");
        ToolTipService.SetToolTip(pin, item.Pinned ? "Unpin" : "Pin");
        row.SetPicture(glyph, item.Kind == ClipKind.Image ? item.ContentHash : null,
            () => Task.Run(() => _services.Clipboard.Load(item.Id)?.ImagePng));
        return $"{item.Preview}, {row.Caption.Text}{(item.Pinned ? ", pinned" : "")}";
    }

    private static string Age(TimeSpan age) => age switch
    {
        { TotalMinutes: < 1 } => "Now",
        { TotalHours: < 1 } => $"{(int)age.TotalMinutes} min ago",
        { TotalDays: < 1 } => $"{(int)age.TotalHours} h ago",
        _ => $"{(int)age.TotalDays} d ago",
    };

    private bool OnItemKey(ClipItem item, VirtualKey key)
    {
        if (key == VirtualKey.Delete) Delete(item);
        else if (key == VirtualKey.P) TogglePin(item);
        else return false;
        return true;
    }

    private async void Copy(ClipItem item)
    {
        if (await _services.Clipboard.CopyAsync(item.Id)) _services.Shell.Close();
        else if (_active) _footer.Show("Another program is using the clipboard. Try again.", announce: true);
    }

    // Off the UI thread: the database may be busy, and deleting overwrites what was there. Changed updates the list.
    private void Delete(ClipItem item) => Task.Run(() => _services.Clipboard.Delete(item.Id));

    private void TogglePin(ClipItem item) => Task.Run(() => _services.Clipboard.SetPinned(item.Id, !item.Pinned));

    private void TogglePause() => _services.Clipboard.IsPaused = !_services.Clipboard.IsPaused; // Changed updates the button

    private void AskClear() => _footer.Ask("Delete everything except pinned items?", "Delete", () => Task.Run(() => _services.Clipboard.Clear(includePinned: false)));
}
