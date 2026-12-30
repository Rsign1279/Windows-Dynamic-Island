using System.Globalization;
using System.Text;

namespace Island.Core.Launcher;

/// <summary>Ranks names against a typed query. Tiers are 100 apart, so usage and length only reorder within one.</summary>
public static class FuzzyMatcher
{
    private const int MaxQuery = 64;

    /// <summary>Folds case and accents so that "editeur" finds "Éditeur". Compute once per name.</summary>
    public static string Fold(string text)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var c in text.Trim().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) folded.Append(char.ToLowerInvariant(c));
        return folded.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Higher is better, 0 is no match. Both arguments must be folded; <paramref name="wordStarts"/> comes from
    /// <see cref="WordStarts"/>.
    /// </summary>
    public static int Score(string query, string name, IReadOnlyList<int> wordStarts)
    {
        if (query.Length is 0 or > MaxQuery || name.Length == 0) return 0;
        var brevity = 20 - Math.Min(20, name.Length / 3);
        if (name == query) return 1000;
        if (name.StartsWith(query, StringComparison.Ordinal)) return 900 + brevity;
        if (wordStarts.Any(i => string.CompareOrdinal(name, i, query, 0, query.Length) == 0)) return 800 + brevity;
        if (AllTermsStartWords(query, name, wordStarts)) return 700 + brevity;
        if (query.Length >= 2 && MatchesInitials(query, name, wordStarts)) return 600 + brevity;
        if (query.Length >= 2 && name.Contains(query, StringComparison.Ordinal)) return 500 + brevity;
        return query.Length >= 3 ? Subsequence(query, name, wordStarts) : 0;
    }

    /// <summary>Indexes in the folded name where a word begins, including after camel-case humps in the original.</summary>
    public static int[] WordStarts(string original, string folded)
    {
        // Folding normally keeps length. Where it does not, camel-case information is skipped rather than misaligned.
        var source = original.Trim() is { } trimmed && trimmed.Length == folded.Length ? trimmed : folded;
        return Enumerable.Range(0, source.Length).Where(i => char.IsLetterOrDigit(source[i])
            && (i == 0 || !char.IsLetterOrDigit(source[i - 1])
                || (char.IsUpper(source[i]) && char.IsLower(source[i - 1]))
                || (char.IsDigit(source[i]) && !char.IsDigit(source[i - 1])))).ToArray();
    }

    private static bool AllTermsStartWords(string query, string name, IReadOnlyList<int> starts)
    {
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return terms.Length > 1 && terms.All(t => starts.Any(i => string.CompareOrdinal(name, i, t, 0, t.Length) == 0));
    }

    private static bool MatchesInitials(string query, string name, IReadOnlyList<int> starts)
    {
        var at = 0;
        foreach (var i in starts)
            if (at < query.Length && name[i] == query[at]) at++;
        return at == query.Length;
    }

    /// <summary>Letters in order, beginning at a word start and not too spread out; 300 to 400.</summary>
    private static int Subsequence(string query, string name, IReadOnlyList<int> starts)
    {
        var best = 0;
        foreach (var start in starts)
        {
            if (name[start] != query[0]) continue;
            int at = 1, gaps = 0;
            for (var i = start + 1; i < name.Length && at < query.Length; i++)
            {
                if (name[i] == query[at]) at++;
                else gaps++;
            }
            if (at == query.Length && gaps <= query.Length * 2) best = Math.Max(best, 400 - Math.Min(100, gaps * 8));
        }
        return best;
    }
}
