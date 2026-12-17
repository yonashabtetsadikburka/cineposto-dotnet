using CinePosto.Web.Catalog;

namespace CinePosto.Web.Films;

/// <summary>
/// The genres of a film as the filters use them. The sources write them in many ways ("animazione", "Dramma / Storia",
/// "Thriller - Giallo"): here a text with more genres is split, the capital letters do not count, and two names of one
/// genre are the same. The data stays as it is.
/// </summary>
public static class FilmGenres
{
    private static readonly string[] Separators = ["/", ",", ";", " - ", " – "];

    private static readonly Dictionary<string, string> SameAs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Dramma"] = "Drammatico",
        ["Storia"] = "Storico",
    };

    /// <summary>The genres of a film, each once, with a capital letter.</summary>
    public static IReadOnlyList<string> Of(FilmInfo film)
    {
        ArgumentNullException.ThrowIfNull(film);
        return [.. (film.Genres ?? [])
            .SelectMany(g => g.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(g => SameAs.GetValueOrDefault(g) ?? char.ToUpperInvariant(g[0]) + g[1..])
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The genres of some films, each once, in the order of <paramref name="byName"/>.</summary>
    public static IReadOnlyList<string> Offered(IEnumerable<FilmInfo> films, StringComparer byName) =>
        [.. films.SelectMany(Of).Distinct(StringComparer.OrdinalIgnoreCase).Order(byName)];

    /// <summary>The genres asked for that are offered, written as they are offered.</summary>
    public static IReadOnlyList<string> Known(IReadOnlyList<string> asked, IReadOnlyList<string> offered) =>
        [.. offered.Where(g => asked.Contains(g, StringComparer.OrdinalIgnoreCase))];

    /// <summary>True when the film has one of the genres, or none is asked for.</summary>
    public static bool Matches(FilmInfo film, IReadOnlyList<string> genres) =>
        genres.Count == 0 || Of(film).Any(g => genres.Contains(g, StringComparer.OrdinalIgnoreCase));
}
