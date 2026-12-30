using Island.App.Controls;
using Island.App.Views.Shelf;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace Island.App.Views.Launcher;

/// <summary>One line of a <see cref="SearchList{T}"/>: picture, title, caption, and actions that appear on hover.</summary>
internal sealed partial class ItemRow : Grid
{
    public const double RowHeight = 44;
    private const double LeadSize = 28;
    private readonly FontIcon _glyph = Ui.Icon("", 16, Tokens.TextSecondary);
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private string? _imageKey;

    public object? Item { get; private set; }
    public TextBlock Title { get; } = Ui.Text(null);
    public TextBlock Caption { get; } = Ui.Text(null, Tokens.TextCaption, Tokens.TextTertiary);
    public StackPanel Actions { get; } = new() { Orientation = Orientation.Horizontal, Opacity = 0 };
    /// <summary>Shown at the right end while the actions are hidden.</summary>
    public FontIcon Badge { get; } = Ui.Icon("\uE718", 12, Tokens.TextTertiary);

    public ItemRow()
    {
        Height = RowHeight;
        ColumnSpacing = Tokens.S3;
        Background = Tokens.Brush(global::Windows.UI.Color.FromArgb(0, 0, 0, 0)); // hit-testable everywhere
        ColumnDefinitions.Add(new() { Width = new GridLength(LeadSize) });
        ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Title);
        text.Children.Add(Caption);
        Badge.HorizontalAlignment = HorizontalAlignment.Right;
        Badge.Margin = new Thickness(0, 0, Tokens.S2, 0);
        Children.Add(_glyph);
        Children.Add(_image);
        Children.Add(text.At(column: 1));
        Children.Add(Badge.At(column: 2));
        Children.Add(Actions.At(column: 2));
        PointerEntered += (_, _) => ShowActions(true);
        PointerExited += (_, _) => ShowActions(false);
        ShowActions(false);
    }

    /// <summary>Adds a pointer shortcut. The keyboard and the context menu offer the same action.</summary>
    public Button AddAction(string glyph, string name, Action run)
    {
        var button = Ui.IconButton(glyph, name, run, 13, 28);
        button.IsTabStop = false;
        Actions.Children.Add(button);
        return button;
    }

    private void ShowActions(bool show)
    {
        Actions.Opacity = show ? 1 : 0;
        Actions.IsHitTestVisible = show;
        Badge.Opacity = show ? 0 : 1;
    }

    public void SetItem(object? item) => Item = item;

    /// <summary>Shows the glyph until the picture with this key has loaded, or for good when there is none.</summary>
    public async void SetPicture(string glyph, string? key, Func<Task<byte[]?>>? load)
    {
        if (key is not null && key == _imageKey) return;
        _glyph.Glyph = glyph;
        _glyph.Visibility = Visibility.Visible;
        _image.Source = null;
        _imageKey = key;
        if (key is null || load is null) return;
        try
        {
            if (await load() is not { } png || _imageKey != key) return;
            var source = await PanelUi.DecodeAsync(png, LeadSize);
            if (_imageKey != key) return; // the row was reused meanwhile
            _image.Source = source;
            _glyph.Visibility = Visibility.Collapsed;
        }
        catch (Exception)
        {
            // An undecodable picture leaves the glyph in place.
            if (_imageKey == key) _imageKey = null;
        }
    }
}

/// <summary>
/// A search box over a virtualized list. Enter acts on the highlighted item from either; Down moves into the list, Up
/// from the first item returns, and typing in the list continues the search.
/// </summary>
internal sealed class SearchList<T> where T : class
{
    private readonly Func<ItemRow> _createRow;
    private readonly Func<ItemRow, T, string> _bind;
    private readonly Func<T, object> _key;
    private IReadOnlyList<T> _items = [];

    public TextBox Box { get; }
    /// <summary>The search box with its icon and background.</summary>
    public Grid BoxHost { get; }
    public ListView List { get; } = new() { Padding = new Thickness(0) };
    public T? Selected => List.SelectedItem as T;

    public event Action? QueryChanged;
    public event Action<T>? Invoked;
    /// <summary>Delete, or Ctrl plus a letter, on the highlighted item. Return true when handled.</summary>
    public Func<T, VirtualKey, bool>? ItemKey { get; set; }
    public Action<T, FrameworkElement, Point?>? Menu { get; set; }
    /// <summary>Handles Down in the search box while something other than the list is shown.</summary>
    public Func<bool>? MoveDown { get; set; }

    /// <param name="bind">Fills a row and returns its accessible name.</param>
    /// <param name="key">Identity used to keep the highlight when the items change.</param>
    public SearchList(string placeholder, string listName, Func<ItemRow> createRow, Func<ItemRow, T, string> bind, Func<T, object> key)
    {
        (_createRow, _bind, _key) = (createRow, bind, key);
        Box = CreateBox(placeholder);
        BoxHost = new Grid { Height = 36, Background = Tokens.Brush(Tokens.Fill), CornerRadius = new CornerRadius(Tokens.InnerRadius) };
        var glyph = Ui.Icon("\uE721", 13, Tokens.TextTertiary);
        glyph.HorizontalAlignment = HorizontalAlignment.Left;
        glyph.Margin = new Thickness(Tokens.S3, 0, 0, 0);
        BoxHost.Children.Add(glyph);
        BoxHost.Children.Add(Box);

        PanelUi.StyleList(List, "ListViewItem", Tokens.FillHover);
        AutomationProperties.SetName(List, listName);
        List.ContainerContentChanging += OnContainerContentChanging;
        List.ItemClick += (_, e) => { if (e.ClickedItem is T item) Invoked?.Invoke(item); };
        List.ContextRequested += OnContextRequested;
        List.PreviewKeyDown += OnListKey;
        List.CharacterReceived += OnCharacter;
        Box.PreviewKeyDown += OnBoxKey;
        Box.TextChanged += (_, _) => QueryChanged?.Invoke();
    }

    private static TextBox CreateBox(string placeholder)
    {
        var box = new TextBox
        {
            PlaceholderText = placeholder, FontFamily = Tokens.Font, FontSize = Tokens.TextBody, MaxLength = 256,
            BorderThickness = new Thickness(0), Margin = new Thickness(28, 0, Tokens.S1, 0), VerticalAlignment = VerticalAlignment.Center,
            IsSpellCheckEnabled = false, IsTextPredictionEnabled = false,
        };
        AutomationProperties.SetName(box, placeholder);
        var clear = Tokens.Brush(global::Windows.UI.Color.FromArgb(0, 0, 0, 0));
        foreach (var state in (string[])["", "PointerOver", "Focused"])
        {
            box.Resources["TextControlBackground" + state] = clear;
            box.Resources["TextControlBorderBrush" + state] = clear;
            box.Resources["TextControlForeground" + state] = Tokens.Brush(Tokens.TextPrimary);
            box.Resources["TextControlPlaceholderForeground" + state] = Tokens.Brush(Tokens.TextTertiary);
        }
        box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        return box;
    }

    /// <summary>Replaces the items and keeps the highlight on the same item, or else at the same place.</summary>
    public void Show(IReadOnlyList<T> items, bool resetHighlight)
    {
        if (!resetHighlight && items.SequenceEqual(_items)) return;
        var focused = PanelUi.ContainsFocus(List);
        var key = Selected is { } selected ? _key(selected) : null;
        var index = resetHighlight ? 0 : Math.Max(0, items.ToList().FindIndex(i => _key(i).Equals(key)) is var found and >= 0 ? found : List.SelectedIndex);
        _items = items;
        List.ItemsSource = items.ToList();
        List.SelectedIndex = Math.Min(index, items.Count - 1);
        if (focused && !FocusItem(List.SelectedIndex)) Box.Focus(FocusState.Programmatic);
        else if (items.Count > 0) List.ScrollIntoView(List.SelectedItem);
    }

    private bool FocusItem(int index)
    {
        if (index < 0 || index >= _items.Count) return false;
        List.SelectedIndex = index;
        List.ScrollIntoView(List.SelectedItem);
        List.UpdateLayout(); // realizes the container when it was scrolled out
        return List.ContainerFromIndex(index) is ListViewItem container && container.Focus(FocusState.Keyboard);
    }

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (e.ItemContainer.ContentTemplateRoot is not Grid root) return;
        if (root.Children.FirstOrDefault() is not ItemRow row)
        {
            row = _createRow();
            root.Children.Add(row);
            e.ItemContainer.Padding = new Thickness(Tokens.S2, 0, Tokens.S1, 0);
            e.ItemContainer.MinHeight = ItemRow.RowHeight;
            e.ItemContainer.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        }
        e.Handled = true;
        row.SetItem(e.InRecycleQueue ? null : e.Item);
        if (!e.InRecycleQueue && e.Item is T item) AutomationProperties.SetName(e.ItemContainer, _bind(row, item));
    }

    private void OnBoxKey(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Down:
                // The first item is already highlighted, so Down means the second one.
                e.Handled = MoveDown?.Invoke() == true || FocusItem(Math.Min(List.SelectedIndex + 1, _items.Count - 1));
                break;
            case VirtualKey.Enter when Selected is { } item:
                e.Handled = true;
                Invoked?.Invoke(item);
                break;
            case VirtualKey.Escape when Box.Text.Length > 0:
                e.Handled = true;
                Box.Text = "";
                break;
            case VirtualKey.Delete when Box.Text.Length > 0:
                break; // edits the query
            default:
                e.Handled = RunItemKey(e);
                break;
        }
    }

    private void OnListKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Up && List.SelectedIndex <= 0) e.Handled = Box.Focus(FocusState.Keyboard);
        else e.Handled = RunItemKey(e);
    }

    /// <summary>Auto-repeat is ignored: holding Delete to empty the search box must not go on to delete items.</summary>
    private bool RunItemKey(KeyRoutedEventArgs e) =>
        !e.KeyStatus.WasKeyDown
        && (e.Key == VirtualKey.Delete || (PanelUi.IsControlDown() && e.Key is >= VirtualKey.A and <= VirtualKey.Z))
        && Selected is { } item && ItemKey?.Invoke(item, e.Key) == true;

    /// <summary>Continues typing in the search box.</summary>
    public void OnCharacter(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        if (char.IsControl(e.Character) || e.Character == ' ') return;
        e.Handled = true;
        Box.Focus(FocusState.Programmatic);
        Box.Text += e.Character;
        Box.SelectionStart = Box.Text.Length;
    }

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        // By pointer the source is inside a row; by keyboard it is the focused container.
        var source = e.OriginalSource as DependencyObject;
        while (source is not null and not ListViewItem && source != List) source = VisualTreeHelper.GetParent(source);
        if (source is not ListViewItem container || List.ItemFromContainer(container) is not T item) return;
        e.Handled = true;
        List.SelectedItem = item;
        Menu?.Invoke(item, container, PanelUi.MenuPosition(e, container));
    }
}
