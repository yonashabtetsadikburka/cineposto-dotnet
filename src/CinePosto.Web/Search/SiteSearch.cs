using System.Globalization;
using System.Text;
using CinePosto.Web.Catalog;

namespace CinePosto.Web.Search;

/// <summary>A city that has cinemas.</summary>
/// <param name="Name">The name, such as "Perugia".</param>
/// <param name="Province">The name of its province.</param>
/// <param name="Url">The page of its cinemas.</param>
/// <param name="CinemaCount">How many they are.</param>
public sealed record FoundCity(string Name, string Province, string Url, int CinemaCount);

/// <summary>
/// The search for films, cities and cinemas, on the server. Case, accents and punctuation are ignored ("e" finds "è"), and a
/// result has every word of the query, in any order.
/// </summary>
public static class SiteSearch
{
    /// <summary>A shorter query finds nothing: it would match almost everything.</summary>
    public const int MinQueryLength = 2;

    /// <summary>The longest query read: what is beyond it is cut.</summary>
    public const int MaxQueryLength = 80;

    /// <summary>Lower case, without accents, and only letters and digits separated by one space.</summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        StringBuilder folded = new(text.Length);
        bool space = false;
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            char lower = char.ToLowerInvariant(c);
            if (lower is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                if (space && folded.Length > 0)
                {
                    folded.Append(' ');
                }

                folded.Append(lower);
                space = false;
            }
            else
            {
                space = true;
            }
        }

        return folded.ToString();
    }

    /// <summary>The query as it is searched: trimmed and cut at <see cref="MaxQueryLength"/>.</summary>
    public static string Clean(string? query)
    {
        string text = (query ?? string.Empty).Trim();
        return text.Length > MaxQueryLength ? text[..MaxQueryLength].Trim() : text;
    }

    /// <summary>The films whose title or original title has every word of the query, ordered by title.</summary>
    public static IReadOnlyList<FilmInfo> Films(IEnumerable<FilmInfo> films, string? query, CultureInfo culture, int limit = 50) =>
        Find(films, query, f => $"{f.Title} {f.OriginalTitle}", f => f.Title, culture, limit);

    /// <summary>The cinemas whose name or city has every word of the query, ordered by name.</summary>
    public static IReadOnlyList<CinemaInfo> Cinemas(IEnumerable<CinemaInfo> cinemas, string? query, CultureInfo culture, int limit = 20) =>
        Find(cinemas, query, c => $"{c.Name} {c.City}", c => c.Name, culture, limit);

    /// <summary>The cities with cinemas whose name has every word of the query, ordered by name.</summary>
    public static IReadOnlyList<FoundCity> Cities(IEnumerable<CinemaInfo> cinemas, string? query, CultureInfo culture, int limit = 20) =>
        Find(
            cinemas
                .Where(c => c is { RegionSlug: not null, ProvinceSlug: not null, CitySlug: not null })
                .GroupBy(c => $"/cinema/{c.RegionSlug}/{c.ProvinceSlug}/{c.CitySlug}", StringComparer.Ordinal)
                .Select(g => new FoundCity(g.First().City, g.First().Province ?? string.Empty, g.Key, g.Count())),
            query,
            c => c.Name,
            c => c.Name,
            culture,
            limit);

    private static IReadOnlyList<T> Find<T>(IEnumerable<T> items, string? query, Func<T, string> text, Func<T, string> name, CultureInfo culture, int limit)
    {
        string folded = Fold(Clean(query));
        if (folded.Length < MinQueryLength)
        {
            return [];
        }

        string[] words = folded.Split(' ');
        return [.. items
            .Where(item =>
            {
                string haystack = Fold(text(item));
                return words.All(word => haystack.Contains(word, StringComparison.Ordinal));
            })
            .OrderBy(name, StringComparer.Create(culture, ignoreCase: false))
            .Take(limit)];
    }
}
