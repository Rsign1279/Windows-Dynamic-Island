using System.Text.RegularExpressions;

namespace Island.Core.Clipboard;

public enum SensitiveKind { PrivateKey, Token, Credential, CardNumber, RandomSecret }

/// <summary>
/// Heuristic filter for text that looks like a secret. It misses secrets with no recognizable shape (short or
/// word-based passwords, prose around a password) and can flag harmless random-looking strings. It is a second line
/// of defense behind the clipboard exclusion formats that password managers set, not a guarantee.
/// </summary>
public static partial class SensitiveContentDetector
{
    // No pattern has nested or adjacent overlapping quantifiers, so matching stays linear in practice. The timeout is a
    // backstop; hitting it counts as sensitive.
    private const int TimeoutMs = 500;

    [GeneratedRegex(@"-----BEGIN (?:[A-Z0-9]{1,20} ){0,4}PRIVATE KEY(?: BLOCK)?-----|PuTTY-User-Key-File-\d", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex PrivateKey();

    [GeneratedRegex(
        """
        (?<![A-Za-z0-9])(?:
          eyJ[\w-]{8,}\.eyJ[\w-]{8,}\.[\w-]*            # JWT
        | sk-[\w-]{20,}                                  # OpenAI, Anthropic
        | gh[pousr]_[A-Za-z0-9]{36,} | github_pat_\w{40,}
        | glpat-[\w-]{20,}
        | xox[abeoprs]-[\w-]{10,} | xapp-\d-[\w-]{10,}   # Slack
        | (?:AKIA|ASIA)[A-Z0-9]{16}(?![A-Za-z0-9])       # AWS access key id
        | AIza[\w-]{35} | ya29\.[\w-]{20,} | GOCSPX-[\w-]{20,}
        | npm_[A-Za-z0-9]{36} | pypi-[\w-]{50,}
        | [srp]k_(?:live|test)_[A-Za-z0-9]{16,} | whsec_[\w+/=]{20,}
        | SG\.[\w-]{16,}\.[\w-]{16,}
        | hf_[A-Za-z0-9]{30,} | dop_v1_[a-f0-9]{64}
        | hooks\.slack\.com/services/T\w+/
        )
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace, TimeoutMs)]
    private static partial Regex Token();

    [GeneratedRegex(
        """
          ://[^\s/:@]{1,256}:[^\s/@]{1,256}@                                                   # user:password@host
        | \b(?i:bearer|basic)[ ][\w.~+/-]{20,}
        | (?<![A-Za-z0-9])AccountKey=[A-Za-z0-9+/]{40,}
        | ^(?:export[ ])?[A-Z0-9_]{0,60}(?:PASSWORD|SECRET|TOKEN|API_KEY|PRIVATE_KEY)[A-Z0-9_]{0,60}=["']?(?!\d+(?:\s|$))[^\s"'$<{]{6,} # .env line
        """, RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace | RegexOptions.Multiline, TimeoutMs)]
    private static partial Regex Credential();

    // Unbroken, or grouped 4-4-4-n / 4-6-5 with one consistent separator.
    [GeneratedRegex(@"(?<![\w.-])(?:\d{13,19}|\d{4}([ -])\d{4}\1\d{4}\1\d{1,7}|3[47]\d{2}([ -])\d{6}\2\d{5})(?![\w-])", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex CardCandidate();

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[A-Za-z]{2,}$", RegexOptions.CultureInvariant, TimeoutMs)]
    private static partial Regex Email();

    /// <summary>What the text appears to contain, or null.</summary>
    public static SensitiveKind? Detect(string text)
    {
        try
        {
            if (PrivateKey().IsMatch(text)) return SensitiveKind.PrivateKey;
            if (Token().IsMatch(text)) return SensitiveKind.Token;
            if (Credential().IsMatch(text)) return SensitiveKind.Credential;
            foreach (var match in CardCandidate().EnumerateMatches(text))
                if (IsCardNumber(text.AsSpan(match.Index, match.Length))) return SensitiveKind.CardNumber;
            return IsRandomSecret(text.Trim()) ? SensitiveKind.RandomSecret : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return SensitiveKind.Token;
        }
    }

    internal static bool IsCardNumber(ReadOnlySpan<char> text)
    {
        Span<int> digits = stackalloc int[19];
        var n = 0;
        foreach (var c in text)
        {
            if (!char.IsAsciiDigit(c)) continue;
            if (n == digits.Length) return false;
            digits[n++] = c - '0';
        }
        if (n < 13 || digits[0] is < 2 or > 6) return false; // the major networks; also rules out Unix timestamps
        var sum = 0;
        for (var i = 0; i < n; i++)
        {
            var d = digits[n - 1 - i];
            if (i % 2 == 1 && (d *= 2) > 9) d -= 9;
            sum += d;
        }
        return sum % 10 == 0;
    }

    /// <summary>
    /// A single word that looks generated. Separators split it first, so paths, versions, GUIDs and kebab-case names are
    /// judged by their parts. Hex digests (commit ids) have too few character classes to match.
    /// </summary>
    private static bool IsRandomSecret(string word)
    {
        if (word.Length is < 10 or > 512 || word.Any(char.IsWhiteSpace) || word.Any(c => c > 126)) return false;
        if (ClipContent.IsUrl(word) || Email().IsMatch(word)) return false;

        var part = word.Split('-', '_', '.', '/', '\\', ':', ',', '(', ')', '[', ']', '{', '}', '"', '\'', '<', '>').MaxBy(p => p.Length)!;
        bool lower = part.Any(char.IsAsciiLetterLower), upper = part.Any(char.IsAsciiLetterUpper), symbol = part.Any(char.IsPunctuation) || part.Any(char.IsSymbol);
        var digitRuns = part.Where((c, i) => char.IsAsciiDigit(c) && (i == 0 || !char.IsAsciiDigit(part[i - 1]))).Count();
        if (!lower || !upper || digitRuns == 0) return false;
        // Names such as "getUserById2" have the same classes, so without symbols ask for more length and scattered digits.
        return symbol ? part.Length >= 10 && Entropy(part) >= 3.0 : part.Length >= 16 && digitRuns >= 2 && Entropy(part) >= 3.5;
    }

    /// <summary>Shannon entropy in bits per character.</summary>
    private static double Entropy(string s) =>
        s.GroupBy(c => c).Sum(g => (double)g.Count() / s.Length is var p ? -p * Math.Log2(p) : 0);
}
