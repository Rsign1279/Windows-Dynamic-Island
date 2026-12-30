using System.Globalization;
using System.Text;

namespace Island.Core.Clipboard;

/// <summary>Makes untrusted text safe to show on one line.</summary>
public static class DisplayText
{
    /// <summary>
    /// Collapses whitespace, drops control and invisible formatting characters (including the bidirectional overrides
    /// used to disguise file names) and cuts to <paramref name="max"/> UTF-16 units without splitting a character.
    /// </summary>
    public static string Clean(string? text, int max)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var result = new StringBuilder(Math.Min(text.Length, max) + 1);
        var space = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                space = result.Length > 0;
                continue;
            }
            // Zero-width joiner is kept because emoji sequences need it.
            if (rune.Value != 0x200D && Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format) continue;
            if (result.Length + (space ? 1 : 0) + rune.Utf16SequenceLength > max)
            {
                if (result.Length == max && max > 0) result.Length -= char.IsLowSurrogate(result[^1]) ? 2 : 1;
                return result.Append('…').ToString();
            }
            if (space) result.Append(' ');
            space = false;
            result.Append(rune);
        }
        return result.ToString();
    }
}
