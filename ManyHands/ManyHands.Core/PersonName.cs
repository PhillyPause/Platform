using System.Text;

namespace ManyHands.Core;

/// <summary>
/// A name in its proper case, for greeting someone. People type "maya okafor"
/// or "MAYA OKAFOR" into a form, and an email that greets them that way reads
/// like a machine wrote it. What they typed is what we keep: only the greeting
/// is put right, and a word already in mixed case ("DeShawn", "McKay") is left
/// as its owner wrote it.
/// </summary>
public static class PersonName
{
    private const int LongestInitials = 2;
    private const int ShortestMc = 5;

    /// <summary>The small words inside a name, lower-case unless they begin or end it.</summary>
    private static readonly HashSet<string> Particles = new(StringComparer.OrdinalIgnoreCase)
    {
        "al", "bin", "bint", "da", "das", "de", "del", "della", "den", "der", "di", "dos", "du",
        "ibn", "la", "le", "ten", "ter", "van", "von", "y"
    };

    private static readonly HashSet<string> Numerals = new(StringComparer.OrdinalIgnoreCase) { "II", "III", "IV" };

    public static string Proper(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var shouting = !name.Any(char.IsLower);

        for (var i = 0; i < words.Length; i++)
            words[i] = Word(words[i], first: i == 0, last: i == words.Length - 1, shouting);

        return string.Join(' ', words);
    }

    private static string Word(string word, bool first, bool last, bool shouting)
    {
        var hasUpper = word.Any(char.IsUpper);
        if (hasUpper && word.Any(char.IsLower)) return word;

        if (!first && Numerals.Contains(word)) return word.ToUpperInvariant();
        if (!first && !last && Particles.Contains(word)) return word.ToLowerInvariant();
        if (hasUpper && IsInitials(word, shouting)) return word;

        return Capitalize(word.ToLowerInvariant());
    }

    /// <summary>"JD" is somebody's initials. In a name typed all in capitals, "JO" is not.</summary>
    private static bool IsInitials(string word, bool shouting) =>
        word.Count(char.IsLetter) <= LongestInitials && !(shouting && word.Any(c => "AEIOUY".Contains(c)));

    /// <summary>A capital on each part: "Smith-Jones", "O'Brien", "McDonald".</summary>
    private static string Capitalize(string word)
    {
        var proper = new StringBuilder(word);
        var start = -1;

        for (var i = 0; i < word.Length; i++)
        {
            var c = word[i];
            if (c is '-' or '.')
            {
                start = -1;
            }
            else if (c is '\'' or '’')
            {
                // One letter before it is a prefix (O'Brien, D'Angelo); more is
                // part of the name (Sa'ad).
                if (start >= 0 && i - start == 1) start = -1;
            }
            else if (char.IsLetter(c) && start < 0)
            {
                start = i;
                proper[i] = char.ToUpperInvariant(c);
                if (word.Length - i >= ShortestMc && word.AsSpan(i).StartsWith("mc", StringComparison.Ordinal))
                    proper[i + 2] = char.ToUpperInvariant(word[i + 2]);
            }
        }

        return proper.ToString();
    }
}
