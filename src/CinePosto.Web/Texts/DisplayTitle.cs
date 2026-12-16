using System.Globalization;
using System.Text.RegularExpressions;

namespace CinePosto.Web.Texts;

/// <summary>
/// Some sources send titles all in capital letters, a few all in small letters. Those are shown in sentence case, as
/// Italian titles are written. A title that mixes capital and small letters is left as the source has it.
/// </summary>
public static partial class DisplayTitle
{
    /// <summary>The title as the pages show it.</summary>
    public static string Of(string? title, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.GetCultureInfo("it-IT");
        string text = title ?? string.Empty;

        // A title all in small letters is treated as the same title in capitals, so the same words keep their
        // capitals ("rocky iv" is "Rocky IV", "godzilla 3d" is "Godzilla 3D").
        if (!CapitalLetter().IsMatch(text) && SmallLetter().Count(text) >= 2)
        {
            text = text.ToUpper(culture);
        }

        if (SmallLetter().IsMatch(text) || CapitalLetter().Count(text) < 2)
        {
            return text;
        }

        // Capital letter at the start and after the end of a sentence, a colon or a spaced dash.
        string cased = SentenceStart().Replace(
            text.ToLower(culture),
            m => m.Groups[1].Value + m.Groups[2].Value.ToUpper(culture));

        string[] originals = Spaces().Split(text);
        string[] words = Spaces().Split(cased);
        if (originals.Length != words.Length)
        {
            return cased;
        }

        for (int i = 0; i < words.Length; i++)
        {
            string original = originals[i];
            string? next = i + 2 < originals.Length ? originals[i + 2] : null;
            bool closesPart = next is null || PartEnd().IsMatch(original) || PartStart().IsMatch(next);
            if (KeepsCapitals(original, closesPart))
            {
                words[i] = original;
            }
        }

        return string.Concat(words);
    }

    // Words that keep their capitals: with digits (3D, 4K, F1), dotted initials (M.A.S.H.) and a roman numeral that ends
    // the title or a part of it ("ROCKY IV", "PARTE II: ...").
    private static bool KeepsCapitals(string word, bool closesPart)
    {
        string bare = Edges().Replace(word, string.Empty);
        if (Digit().IsMatch(bare) && Letter().IsMatch(bare))
        {
            return true;
        }

        if (DottedInitials().IsMatch(word))
        {
            return true;
        }

        return closesPart && Roman().IsMatch(bare);
    }

    [GeneratedRegex(@"\p{Ll}")]
    private static partial Regex SmallLetter();

    [GeneratedRegex(@"\p{Lu}")]
    private static partial Regex CapitalLetter();

    [GeneratedRegex(@"(^[^\p{L}\p{N}]*|[.!?:]\s+|\s[-–—]\s+)(\p{L})")]
    private static partial Regex SentenceStart();

    [GeneratedRegex(@"(\s+)")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[:.!?]$")]
    private static partial Regex PartEnd();

    [GeneratedRegex(@"^[-–—:]")]
    private static partial Regex PartStart();

    [GeneratedRegex(@"^[^\p{L}\p{N}]+|[^\p{L}\p{N}]+$")]
    private static partial Regex Edges();

    [GeneratedRegex(@"\p{N}")]
    private static partial Regex Digit();

    [GeneratedRegex(@"\p{L}")]
    private static partial Regex Letter();

    [GeneratedRegex(@"^(?:\p{L}\.){2,}$")]
    private static partial Regex DottedInitials();

    // From II to XX. A single I, V or X is left out: it is too often a word or an initial.
    [GeneratedRegex(@"^(?:II|III|IV|VI|VII|VIII|IX|XI|XII|XIII|XIV|XV|XVI|XVII|XVIII|XIX|XX)$")]
    private static partial Regex Roman();
}
