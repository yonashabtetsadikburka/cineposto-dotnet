using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace CinePosto.Domain.Text;

/// <summary>Port of the legacy Python title normalizer (parity first, see ADR 0002).</summary>
/// <remarks>
/// Two deliberate changes: the number at the end of a title is kept, because "Toy Story 4" is not "Toy Story", and a title
/// that is only a year ("1917") is kept too, instead of becoming empty. The key also differs on purpose: it leaves out the
/// accents and a language version at the end of the title, so that "Succederà questa notte", "Succedera Questa Notte" and
/// "Succederà questa notte - VOS" are one film.
/// </remarks>
public static partial class TitleNormalizer
{
    /// <summary>Normalizes a scraped film title for display and comparison.</summary>
    public static string Normalize(string title)
    {
        if (string.IsNullOrEmpty(title))
        {
            return string.Empty;
        }

        string t = WebUtility.HtmlDecode(title.Trim());
        t = t.Replace('’', '\'');
        t = t.Replace('‘', '\'');
        t = t.Replace('“', '"');
        t = t.Replace('”', '"');
        t = t.Replace('–', '-');
        t = t.Replace('—', '-');
        t = AmpersandFold().Replace(t, " e ");

        for (int i = 0; i < 3; i++)
        {
            t = TitleSuffixes().Replace(t, string.Empty).Trim();
        }

        t = RieditionSuffix().Replace(t, string.Empty).Trim();
        string withoutYear = YearSuffix().Replace(t, string.Empty).Trim();
        t = withoutYear.Length > 0 ? withoutYear : t;
        t = CASuffix().Replace(t, string.Empty).Trim();
        t = AndWord().Replace(t, string.Empty).Trim();
        t = FranchisePrefixes().Replace(t, string.Empty).Trim();

        t = CollapseWhitespace().Replace(t, " ");

        t = t.Trim(' ', '.', ',', ';', ':', '!', '?', '-', '–', '—');

        return t;
    }

    /// <summary>
    /// Builds the lowercase comparison key for a film title, without accents and without a language version at the end
    /// ("- VOS", "(VO)", "- Lingua originale").
    /// </summary>
    public static string Key(string title)
    {
        string normalized = Normalize(title);
        for (int i = 0; i < 3; i++)
        {
            normalized = VersionSuffix().Replace(normalized, string.Empty).Trim();
        }

        normalized = WithoutAccents(normalized).ToLowerInvariant();
        normalized = KeyStripNonWord().Replace(normalized, string.Empty);
        normalized = KeyStripWhitespace().Replace(normalized, string.Empty);
        return normalized;
    }

    /// <summary>
    /// The key of the first part of a title, before a subtitle after " - ", ": " or ". ": "iswear" for "I SWEAR – È PIÙ
    /// FORTE DI ME". The key of the whole title when it has no subtitle.
    /// </summary>
    public static string MainKey(string title)
    {
        string normalized = Normalize(title);
        for (int i = 0; i < 3; i++)
        {
            normalized = VersionSuffix().Replace(normalized, string.Empty).Trim();
        }

        Match subtitle = SubtitleSeparator().Match(normalized);
        return Key(subtitle.Success && subtitle.Index > 0 ? normalized[..subtitle.Index] : normalized);
    }

    /// <summary>
    /// The language version written at the end of a title ("VOS" in "I Swear - VOS"), or null when there is none.
    /// </summary>
    public static string? LanguageVersion(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        string t = WebUtility.HtmlDecode(title).Trim();
        for (int i = 0; i < 3; i++)
        {
            if (VersionSuffix().Match(t) is { Success: true } version)
            {
                return version.Groups["version"].Value;
            }

            // A suffix that is not a language, as in "Dune - VOST - 3D", can come after it.
            string shorter = TitleSuffixes().Replace(t, string.Empty).Trim();
            if (shorter == t)
            {
                return null;
            }

            t = shorter;
        }

        return null;
    }

    /// <summary>
    /// Of two titles of the same film, the one to show: the one without a language version, then the one with more
    /// accented letters, then the one not written all in capitals. When they are as good, the candidate, as the newer.
    /// </summary>
    public static string PreferredTitle(string current, string candidate)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(candidate);
        return Score(candidate).CompareTo(Score(current)) >= 0 ? candidate : current;

        static (bool, int, bool) Score(string title) => (
            LanguageVersion(title) is null,
            // A surrogate is not a letter, so a single half of a pair is never normalized.
            title.Count(c => char.IsLetter(c) && c > '\u007F' && WithoutAccents(c.ToString()) != c.ToString()),
            title.Any(char.IsLower));
    }

    // Changed on purpose after parity (title_key): the accents are left out, and the letters written in another form
    // ("𝐀") become the plain ones.
    private static string WithoutAccents(string text)
    {
        StringBuilder plain = new(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormKD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                plain.Append(c);
            }
        }

        return plain.ToString().Normalize(NormalizationForm.FormC);
    }

    // Not in the legacy code: where a subtitle starts ("I Swear - È più forte di me", "Dune: Part Three", "Il re dei re. La
    // più grande storia"). Normalize has already turned the long dashes into "-".
    [GeneratedRegex(@"\s+-\s+|\s*:\s+|\.\s+")]
    private static partial Regex SubtitleSeparator();

    // Changed on purpose after parity (title_key): a language version at the end, after a dash or between brackets.
    [GeneratedRegex(@"\s*(?:[-–—]\s*|\(\s*)(?<version>VOS|VOST|VO|OV|V\.O\.?(?:S\.?)?|Lingua originale|In lingua originale|Versione originale(?: sottotitolata)?|Original version|Sottotitolato|Sottotitoli in italiano|Sub ITA)\s*\)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionSuffix();

    // Original Python: re.sub(r"\s*&\s*", " e ", t)
    private static Regex AmpersandFold() => new(@"\s*&\s*");

    // Original Python: _TITLE_SUFFIXES = re.compile(r"\s*[-–]\s*(3D|IMAX|HFR|4DX|ScreenX|EPIC|Dolby Atmos|Dolby Cinema|VIP|Gold|OV|VOST|VO|VF|Versione Originale|Sottotitolato|Sub ITA|Live|Event|F\&S|F&S|Family|Kids|Matinée|Sera|Notte)$", re.IGNORECASE)
    [GeneratedRegex(@"\s*[-–]\s*(3D|IMAX|HFR|4DX|ScreenX|EPIC|Dolby Atmos|Dolby Cinema|VIP|Gold|OV|VOST|VO|VF|Versione Originale|Sottotitolato|Sub ITA|Live|Event|F\&S|F&S|Family|Kids|Matinée|Sera|Notte)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TitleSuffixes();

    // Original Python: _RIEDITION_SUFFIX = re.compile(r"\s+4K\s*\(RIED\.?\s*\d{4}\)\s*(C\.A\.?)?\s*$", re.IGNORECASE)
    [GeneratedRegex(@"\s+4K\s*\(RIED\.?\s*\d{4}\)\s*(C\.A\.?)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RieditionSuffix();

    // Original Python: _YEAR_SUFFIX = re.compile(r"\s*[\(\[]?\s*(?:19|20)\d{2}\s*[\)\]]?\s*$") (case-sensitive, no flags)
    [GeneratedRegex(@"\s*[\(\[]?\s*(?:19|20)\d{2}\s*[\)\]]?\s*$")]
    private static partial Regex YearSuffix();

    // Original Python: _C_A_SUFFIX = re.compile(r"\s+C\.A\.?\s*$", re.IGNORECASE)
    [GeneratedRegex(@"\s+C\.A\.?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CASuffix();

    // Original Python: _AND_WORD = re.compile(r"\bAND\b", re.IGNORECASE)
    [GeneratedRegex(@"\bAND\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AndWord();

    // Original Python: _FRANCHISE_PREFIXES = re.compile(r"^(?:STAR WARS:\s*|MARVEL(?:'S)?\s+|DC\s+|PIXAR\s+|Disney\s+|THE\s+|IL\s+|LA\s+)", re.IGNORECASE)
    [GeneratedRegex(@"^(?:STAR WARS:\s*|MARVEL(?:'S)?\s+|DC\s+|PIXAR\s+|Disney\s+|THE\s+|IL\s+|LA\s+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FranchisePrefixes();

    // Original Python: re.sub(r"\s+", " ", t)
    [GeneratedRegex(@"\s+")]
    private static partial Regex CollapseWhitespace();

    // Original Python (title_key): re.sub(r"[^\w\s]", "", normalized)
    [GeneratedRegex(@"[^\w\s]")]
    private static partial Regex KeyStripNonWord();

    // Original Python (title_key): re.sub(r"\s+", "", normalized)
    [GeneratedRegex(@"\s+")]
    private static partial Regex KeyStripWhitespace();
}
