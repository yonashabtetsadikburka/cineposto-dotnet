using System.Text.RegularExpressions;

namespace CinePosto.Domain.Text;

/// <summary>Faithful port of the legacy Python title matching (parity first, see ADR 0002).</summary>
/// <remarks><see cref="AreSameFilm"/> and <see cref="AreSameCatalogueFilm"/> are not in the legacy code.</remarks>
public static partial class TitleMatcher
{
    /// <summary>The most minutes two durations of one film can differ by, from one cinema to another.</summary>
    public const int DurationTolerance = 3;

    private const int MinMainKeyLength = 4;

    /// <summary>
    /// Returns true when two films are one: the same key, or the same first part of the title with a subtitle on one or
    /// both ("I swear" and "I SWEAR – È PIÙ FORTE DI ME"). With a subtitle both durations must be known and differ by at
    /// most <see cref="DurationTolerance"/> minutes, and the directors, when both are known, must share a name, so that a
    /// sequel ("Dune" and "Dune - Parte due") stays another film.
    /// </summary>
    public static bool AreSameFilm(string titleA, int? durationA, string? directorA, string titleB, int? durationB, string? directorB)
    {
        ArgumentNullException.ThrowIfNull(titleA);
        ArgumentNullException.ThrowIfNull(titleB);
        if (TitleNormalizer.Key(titleA) == TitleNormalizer.Key(titleB))
        {
            return true;
        }

        string main = TitleNormalizer.MainKey(titleA);
        if (main.Length < MinMainKeyLength || main != TitleNormalizer.MainKey(titleB))
        {
            return false;
        }

        if (durationA is not { } a || durationB is not { } b || Math.Abs(a - b) > DurationTolerance)
        {
            return false;
        }

        HashSet<string> namesA = DirectorNames(directorA);
        HashSet<string> namesB = DirectorNames(directorB);
        return namesA.Count == 0 || namesB.Count == 0 || namesA.Overlaps(namesB);
    }

    /// <summary>
    /// Returns true when the catalogue found one film for both titles and the titles have the same first part: "I swear",
    /// whose cinema gives no duration, and "I Swear - È più forte di me". The first part keeps two films apart when the
    /// first result of a search was the wrong film for one of them.
    /// </summary>
    public static bool AreSameCatalogueFilm(string titleA, int? tmdbIdA, string titleB, int? tmdbIdB)
    {
        ArgumentNullException.ThrowIfNull(titleA);
        ArgumentNullException.ThrowIfNull(titleB);
        if (tmdbIdA is not { } a || tmdbIdB is not { } b || a != b)
        {
            return false;
        }

        string main = TitleNormalizer.MainKey(titleA);
        return main.Length >= MinMainKeyLength && main == TitleNormalizer.MainKey(titleB);
    }

    // "Seong-ho Jang" and "Seongho Jang" are one name; "Anthony Russo, Joe Russo" are two.
    private static HashSet<string> DirectorNames(string? directors) =>
        string.IsNullOrWhiteSpace(directors)
            ? []
            : [.. DirectorSeparator().Split(directors).Select(TitleNormalizer.Key).Where(name => name.Length > 0)];

    [GeneratedRegex(@"\s*[,;&/]\s*|\s+(?:e|and)\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DirectorSeparator();

    /// <summary>Returns true when both titles share the same comparison key.</summary>
    public static bool AreEqual(string a, string b)
    {
        return TitleNormalizer.Key(a).Equals(TitleNormalizer.Key(b), StringComparison.Ordinal);
    }

    /// <summary>Returns true when both titles match exactly, by substring, or within a small edit distance.</summary>
    public static bool IsFuzzyMatch(string a, string b)
    {
        string ka = TitleNormalizer.Key(a);
        string kb = TitleNormalizer.Key(b);
        if (ka.Equals(kb, StringComparison.Ordinal))
        {
            return true;
        }

        if (ka.Length >= 4 && kb.Length >= 4 &&
            (kb.Contains(ka, StringComparison.Ordinal) || ka.Contains(kb, StringComparison.Ordinal)))
        {
            return true;
        }

        // Legacy quirk: the threshold is asymmetric, it only uses the length of the first key.
        if (EditDistance.Levenshtein(ka, kb) <= Math.Max(2, ka.Length / 4))
        {
            return true;
        }

        return false;
    }
}
