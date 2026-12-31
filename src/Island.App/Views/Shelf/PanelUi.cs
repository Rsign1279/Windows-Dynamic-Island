using Island.App.Controls;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace Island.App.Views.Shelf;

/// <summary>Pieces shared by the shelf, clipboard and launcher panels.</summary>
internal static class PanelUi
{
    public const double Width = Tokens.ExpandedWidth, Padding = Tokens.S5, FooterHeight = Tokens.ControlHeight;
    public const double ContentWidth = Width - 2 * Padding;
    private static readonly global::Windows.UI.Color Clear = global::Windows.UI.Color.FromArgb(0, 0, 0, 0);

    /// <summary>A virtualizing list needs a template; rows are filled in ContainerContentChanging.</summary>
    public static DataTemplate EmptyTemplate() => (DataTemplate)XamlReader.Load(
        """<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Grid/></DataTemplate>""");

    /// <summary>Replaces the accent selection visuals with the flat token fills.</summary>
    public static void StyleList(ListViewBase list, string prefix, global::Windows.UI.Color selected)
    {
        list.ItemTemplate = EmptyTemplate();
        list.SelectionMode = ListViewSelectionMode.Single;
        list.IsItemClickEnabled = true;
        list.ItemContainerTransitions = [];
        foreach (var (state, color) in (ReadOnlySpan<(string, global::Windows.UI.Color)>)[
            ("", Clear), ("PointerOver", Tokens.Fill), ("Pressed", Tokens.FillPressed),
            ("Selected", selected), ("SelectedPointerOver", selected), ("SelectedPressed", Tokens.FillPressed)])
            list.Resources[$"{prefix}Background{state}"] = Tokens.Brush(color);
        list.Resources[$"{prefix}CornerRadius"] = new CornerRadius(Tokens.InnerRadius);
        list.Resources[$"{prefix}SelectionIndicatorVisualEnabled"] = false;
        foreach (var border in (string[])["SelectedBorderBrush", "SelectedPointerOverBorderBrush", "SelectedPressedBorderBrush", "SelectedInnerBorderBrush", "PointerOverBorderBrush"])
            list.Resources[prefix + border] = Tokens.Brush(Clear);
    }

    /// <summary>
    /// A context menu. It opens in its own window, because the island window is clipped to the black surface, and it
    /// keeps the panel open meanwhile.
    /// </summary>
    public static void ShowMenu(FrameworkElement target, Point? position, IShellNavigator shell, params ReadOnlySpan<(string Glyph, string Label, Action Run)> entries)
    {
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
        foreach (var (glyph, label, run) in entries)
        {
            var item = new MenuFlyoutItem { Text = label, Icon = Ui.Icon(glyph, 14) };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        var hold = shell.HoldOpen();
        menu.Closed += (_, _) => hold.Dispose();
        menu.ShowAt(target, new FlyoutShowOptions { Position = position });
    }

    /// <summary>The position is null when the menu was requested from the keyboard.</summary>
    public static Point? MenuPosition(ContextRequestedEventArgs e, UIElement target) => e.TryGetPosition(target, out var point) ? point : null;

    public static async Task<BitmapImage> DecodeAsync(byte[] png, double height)
    {
        var image = new BitmapImage { DecodePixelType = DecodePixelType.Logical, DecodePixelHeight = (int)height };
        using var stream = new MemoryStream(png).AsRandomAccessStream();
        await image.SetSourceAsync(stream);
        return image;
    }

    public static bool IsControlDown() => InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);

    public static bool ContainsFocus(UIElement element)
    {
        var focused = element.XamlRoot is null ? null : FocusManager.GetFocusedElement(element.XamlRoot) as DependencyObject;
        while (focused is not null && focused != element) focused = VisualTreeHelper.GetParent(focused);
        return focused is not null;
    }
}

/// <summary>The bottom line of a panel: a hint or status, replaced by an inline question when an action needs one.</summary>
internal sealed partial class Footer : Grid
{
    private readonly TextBlock _text = Ui.Text(null, Tokens.TextCaption, Tokens.TextTertiary);
    private readonly Button _confirm, _cancel;
    private Action? _onConfirm;

    public Footer()
    {
        Height = PanelUi.FooterHeight;
        ColumnSpacing = Tokens.S2;
        ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _confirm = Ui.TextButton("", Confirm);
        _cancel = Ui.TextButton("Cancel", Dismiss);
        _confirm.MinWidth = _cancel.MinWidth = 76;
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
        Children.Add(_text);
        Children.Add(_confirm.At(column: 1));
        Children.Add(_cancel.At(column: 2));
        KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape || _onConfirm is null) return;
            e.Handled = true;
            Dismiss();
        };
        Show("");
    }

    /// <summary>Raised when a question is answered either way, so the view can restore its hint and focus.</summary>
    public event Action? Dismissed;

    /// <summary>Ignored while a question is waiting for an answer.</summary>
    public void Show(string message, bool announce = false)
    {
        if (_onConfirm is not null) return;
        _confirm.Visibility = _cancel.Visibility = Visibility.Collapsed;
        SetText(message, Tokens.TextTertiary, announce);
    }

    /// <summary>Focus starts on Cancel, so a stray Enter does nothing.</summary>
    public void Ask(string question, string action, Action onConfirm)
    {
        _onConfirm = onConfirm;
        ((TextBlock)_confirm.Content).Text = action;
        AutomationProperties.SetName(_confirm, action);
        _confirm.Visibility = _cancel.Visibility = Visibility.Visible;
        SetText(question, Tokens.TextPrimary, announce: true);
        _cancel.Focus(FocusState.Programmatic);
    }

    private void SetText(string message, global::Windows.UI.Color color, bool announce)
    {
        _text.Text = message;
        _text.Foreground = Tokens.Brush(color);
        ToolTipService.SetToolTip(_text, _onConfirm is null ? null : message);
        if (announce) FrameworkElementAutomationPeer.CreatePeerForElement(_text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void Confirm()
    {
        var action = _onConfirm;
        Dismiss();
        action?.Invoke();
    }

    private void Dismiss()
    {
        Cancel();
        Dismissed?.Invoke();
    }

    /// <summary>Drops a pending question without an answer, for example because the panel closes.</summary>
    public void Cancel()
    {
        _onConfirm = null;
        Show("");
    }
}
