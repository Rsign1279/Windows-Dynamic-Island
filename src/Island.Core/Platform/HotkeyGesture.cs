namespace Island.Core.Platform;

[Flags]
public enum HotkeyModifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 } // same values as Win32 MOD_*

/// <summary>A global hotkey such as "Ctrl+Alt+Space".</summary>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, int VirtualKey)
{
    private static readonly Dictionary<string, int> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = 0x20, ["Enter"] = 0x0D, ["Tab"] = 0x09, ["Escape"] = 0x1B, ["Backspace"] = 0x08, ["Insert"] = 0x2D, ["Delete"] = 0x2E,
        ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
    };

    /// <summary>
    /// Null when the text is not usable as a global hotkey. Ctrl, Alt or Win is required (except for function keys),
    /// otherwise the hotkey would swallow normal typing in every application.
    /// </summary>
    public static HotkeyGesture? Parse(string? text)
    {
        var modifiers = HotkeyModifiers.None;
        int? key = null;
        foreach (var part in (text ?? "").Split('+', StringSplitOptions.TrimEntries))
        {
            HotkeyModifiers? m = part.ToLowerInvariant() switch
            {
                "ctrl" or "control" => HotkeyModifiers.Ctrl, "alt" => HotkeyModifiers.Alt,
                "shift" => HotkeyModifiers.Shift, "win" or "windows" => HotkeyModifiers.Win, _ => null,
            };
            if (m is { } mod)
            {
                if (key is not null || modifiers.HasFlag(mod)) return null;
                modifiers |= mod;
            }
            else if (key is null && KeyCode(part) is { } code) key = code;
            else return null;
        }
        if (key is not { } vk) return null;
        var isFunctionKey = vk is >= 0x70 and <= 0x87;
        return isFunctionKey || (modifiers & ~HotkeyModifiers.Shift) != 0 ? new(modifiers, vk) : null;
    }

    private static int? KeyCode(string s)
    {
        if (s.Length == 1 && char.ToUpperInvariant(s[0]) is var c and (>= 'A' and <= 'Z' or >= '0' and <= '9')) return c;
        if (s.Length is 2 or 3 && s[0] is 'F' or 'f' && int.TryParse(s.AsSpan(1), out var n) && n is >= 1 and <= 24) return 0x70 + n - 1;
        return Named.TryGetValue(s, out var vk) ? vk : null;
    }

    public override string ToString()
    {
        var vk = VirtualKey;
        var key = vk is >= 'A' and <= 'Z' or >= '0' and <= '9' ? ((char)vk).ToString()
            : vk is >= 0x70 and <= 0x87 ? $"F{vk - 0x6F}"
            : Named.FirstOrDefault(p => p.Value == vk).Key ?? $"0x{vk:X2}";
        var parts = new[] { HotkeyModifiers.Win, HotkeyModifiers.Ctrl, HotkeyModifiers.Alt, HotkeyModifiers.Shift };
        var modifiers = Modifiers;
        return string.Join("+", parts.Where(p => modifiers.HasFlag(p)).Select(p => p.ToString()).Append(key));
    }
}
