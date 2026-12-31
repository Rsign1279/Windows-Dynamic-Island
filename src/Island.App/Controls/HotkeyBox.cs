using Island.Core.Platform;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace Island.App.Controls;

/// <summary>
/// Shows a shortcut such as "Ctrl+Alt+Space" and records a new one after a click. Escape cancels, Backspace or
/// Delete clears.
/// </summary>
public sealed partial class HotkeyBox : Button
{
    private readonly TextBlock _text;
    private readonly string _name;
    private readonly Action<string> _captured;
    private readonly Action<string> _rejected;
    private readonly Func<IDisposable> _pauseHotkeys;
    private string _value;
    private IDisposable? _paused;

    /// <param name="captured">Receives the new shortcut, or "" when it was cleared.</param>
    /// <param name="rejected">Receives the reason when the keys cannot be a shortcut.</param>
    /// <param name="pauseHotkeys">Suspends Island's registered hotkeys until disposed; otherwise Windows swallows those keys.</param>
    public HotkeyBox(string name, string value, Action<string> captured, Action<string> rejected, Func<IDisposable> pauseHotkeys)
    {
        (_name, _value, _captured, _rejected, _pauseHotkeys) = (name, value, captured, rejected, pauseHotkeys);
        _text = Ui.Text(null, Tokens.TextBody, weight: Tokens.Semibold);
        Content = _text;
        MinWidth = 132;
        MinHeight = Tokens.ControlHeight;
        CornerRadius = new CornerRadius(8);
        Ui.Style(this, Tokens.Fill);
        Padding = new Thickness(Tokens.S3, Tokens.S1, Tokens.S3, Tokens.S1);
        Show(value);
        Click += (_, _) => Begin();
        LostFocus += (_, _) => End();
        Unloaded += (_, _) => End();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public void Show(string value)
    {
        _value = value;
        var shown = value.Length == 0 ? "Not set" : value;
        _text.Text = shown;
        _text.Foreground = Tokens.Brush(value.Length == 0 ? Tokens.TextTertiary : Tokens.TextPrimary);
        AutomationProperties.SetName(this, $"{_name}, {shown}");
    }

    private void Begin()
    {
        if (_paused is not null) return;
        _paused = _pauseHotkeys();
        _text.Text = "Press keys";
        _text.Foreground = Tokens.Brush(Tokens.Attention);
        AutomationProperties.SetName(this, $"{_name}, press the new keys, or Escape to cancel");
        Ui.Announce(_text);
    }

    private void End()
    {
        if (_paused is null) return;
        _paused.Dispose();
        _paused = null;
        Show(_value);
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_paused is null) return;
        if (e.Key == VirtualKey.Tab) { End(); return; } // let focus move on
        e.Handled = true;
        if (e.KeyStatus.WasKeyDown) return; // e.g. the Enter key that started the recording, still held

        var modifiers = (Down(VirtualKey.Control) ? HotkeyModifiers.Ctrl : 0) | (Down(VirtualKey.Menu) ? HotkeyModifiers.Alt : 0)
            | (Down(VirtualKey.Shift) ? HotkeyModifiers.Shift : 0)
            | (Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows) ? HotkeyModifiers.Win : 0);
        if (IsModifier(e.Key)) return;
        if (modifiers == HotkeyModifiers.None)
        {
            if (e.Key == VirtualKey.Escape) { End(); return; }
            if (e.Key is VirtualKey.Back or VirtualKey.Delete) { Finish(""); return; }
        }

        var gesture = new HotkeyGesture(modifiers, (int)e.Key);
        if (HotkeyGesture.Parse(gesture.ToString()) == gesture) Finish(gesture.ToString());
        else _rejected(HotkeyGesture.Parse((gesture with { Modifiers = HotkeyModifiers.Ctrl }).ToString()) is null
            ? "That key cannot be used. Try a letter, a digit, a function key or Space."
            : "Add Ctrl or Alt, so the shortcut does not take over normal typing.");
    }

    private void Finish(string value)
    {
        End();
        _captured(value);
    }

    private static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private static bool IsModifier(VirtualKey key) => key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
        or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
        or VirtualKey.LeftWindows or VirtualKey.RightWindows;
}
