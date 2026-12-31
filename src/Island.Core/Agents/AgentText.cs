using System.Globalization;
using System.Text;

namespace Island.Core.Agents;

/// <summary>Makes agent-supplied text safe to show. Nothing here removes text from what the user is asked to approve.</summary>
public static class AgentText
{
    /// <summary>Starts every line of a value in <see cref="ApprovalRequest.FullDetail"/>; lines without it are field names.</summary>
    internal const string ValueMark = "│ ";

    /// <summary>
    /// The fields of a <see cref="ApprovalRequest.FullDetail"/>, so that a view can give names and values a different look.
    /// Whatever is not marked as a value ends up in a name, so nothing is lost.
    /// </summary>
    public static IReadOnlyList<(string Name, string Value)> Fields(string detail)
    {
        List<(string, string)> fields = [];
        List<string> name = [], value = [];
        void End()
        {
            if (name.Count + value.Count > 0) fields.Add((string.Join('\n', name), string.Join('\n', value)));
            name.Clear();
            value.Clear();
        }
        foreach (var line in detail.Split('\n'))
        {
            if (line.StartsWith(ValueMark, StringComparison.Ordinal))
            {
                value.Add(line[ValueMark.Length..]);
                continue;
            }
            if (value.Count > 0) End();
            if (line.Length > 0) name.Add(line);
        }
        End();
        return fields;
    }

    /// <summary>One bounded line for lists and headings. Null when nothing readable is left.</summary>
    public static string? Line(string? text, int max = 160)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var line = string.Join(' ', Visible(text.Length > max * 4 ? Cut(text, max * 4) : text)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length == 0 ? null : line.Length <= max ? line : Cut(line, max - 1).TrimEnd() + "…";
    }

    /// <summary>
    /// Replaces characters that are invisible or that reorder text, such as escape sequences and bidirectional overrides,
    /// with a marker like ⟦U+202E⟧. Line breaks and tabs stay.
    /// </summary>
    public static string Visible(string text)
    {
        StringBuilder? result = null;
        for (var i = 0; i < text.Length;)
        {
            var valid = Rune.TryGetRuneAt(text, i, out var rune);
            var length = valid ? rune.Utf16SequenceLength : 1;
            if (valid && (!IsHidden(rune) || IsHarmless(text, i)))
                result?.Append(text, i, length);
            else
                (result ??= new StringBuilder(text, 0, i, text.Length + 32))
                    .Append("⟦U+").Append((valid ? rune.Value : text[i]).ToString("X4", CultureInfo.InvariantCulture)).Append('⟧');
            i += length;
        }
        return result?.ToString() ?? text;
    }

    public static bool HasHidden(string text) => !ReferenceEquals(Visible(text), text);

    /// <summary>A Windows line break, or the selector that gives a symbol its emoji form.</summary>
    private static bool IsHarmless(string text, int i) =>
        text[i] == '\r' ? i + 1 < text.Length && text[i + 1] == '\n'
        : text[i] == '\uFE0F' && i > 0 && char.GetUnicodeCategory(text, i - 1) == UnicodeCategory.OtherSymbol;

    private static bool IsHidden(Rune r) => r.Value is not ('\n' or '\t') && (Rune.GetUnicodeCategory(r) is
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
        // Blank but not classified as such: Hangul fillers, the Braille blank, variation selectors, the grapheme joiner,
        // Khmer inherent vowels, the null notehead.
        || r.Value is 0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0x2800 or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF)
            or 0x034F or 0x17B4 or 0x17B5 or (>= 0x180B and <= 0x180D) or 0x180F or 0x1D159);

    private static string Cut(string text, int max) =>
        max < text.Length && char.IsHighSurrogate(text[max - 1]) ? text[..(max - 1)] : text[..Math.Min(max, text.Length)];
}
