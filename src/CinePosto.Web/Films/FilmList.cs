using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Home;

namespace CinePosto.Web.Films;

/// <summary>What the page of the films is asked for. Null values are not set; an unknown value is ignored.</summary>
public sealed record FilmListQuery(string? Genre = null, string? City = null, string? Cinema = null, string Sort = FilmListQuery.ByTitle)
{
    /// <summary>The value of <c>ordina</c> that orders by title, the default.</summary>
    public const string ByTitle = "titolo";

    /// <summary>The value of <c>ordina</c> that puts the longest films first.</summary>
    public const string ByDuration = "durata";

    /// <summary>True when the visitor chose a genre, a city or a cinema.</summary>
    public bool HasFilters => Genre is not null || City is not null || Cinema is not null;
}

/// <summary>A film of the day with the number of its cinemas, after the filters.</summary>
public sealed record FilmListItem(FilmInfo Film, int CinemaCount);

/// <summary>
/// The page of the films on one day: the films that pass the filters, and what the filters offer. The query is cleaned:
/// a genre, a city or a cinema that the day does not have is dropped, and so is a cinema outside the chosen city.
/// </summary>
public sealed record FilmList(
    IReadOnlyList<FilmListItem> Items,
    IReadOnlyList<string> Genres,
    IReadOnlyList<string> Cities,
    IReadOnlyList<CinemaInfo> CinemaOptions,
    FilmListQuery Query)
{
    /// <summary>The orders offered, in their order.</summary>
    public static readonly IReadOnlyList<string> Sorts = [FilmListQuery.ByTitle, FilmListQuery.ByDuration];

    public static FilmList Build(
        IReadOnlyList<FilmInfo> films,
        IReadOnlyList<ShowingInfo> showings,
        IReadOnlyList<CinemaInfo> cinemas,
        DateOnly date,
        FilmListQuery query,
        CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(query);
        StringComparer byName = StringComparer.Create(culture, ignoreCase: false);
        IReadOnlyList<ProgrammeEntry> day = HomeModel.DayProgramme(showings, films, cinemas, date);

        IReadOnlyList<string> genres = [.. day.SelectMany(e => e.Film.Genres ?? []).Distinct(StringComparer.Ordinal).Order(byName)];
        IReadOnlyList<string> cities = [.. cinemas.Select(c => c.City).Where(c => !string.IsNullOrEmpty(c)).Distinct(StringComparer.Ordinal).Order(byName)];

        string? genre = genres.Contains(query.Genre, StringComparer.Ordinal) ? query.Genre : null;
        string? city = cities.Contains(query.City, StringComparer.Ordinal) ? query.City : null;
        IReadOnlyList<CinemaInfo> options = [.. cinemas.Where(c => city is null || c.City == city).OrderBy(c => c.Name, byName)];
        string? cinema = options.Any(c => c.Slug == query.Cinema) ? query.Cinema : null;
        string sort = Sorts.Contains(query.Sort, StringComparer.Ordinal) ? query.Sort : FilmListQuery.ByTitle;

        IEnumerable<FilmListItem> items = day
            .Where(e => genre is null || (e.Film.Genres ?? []).Contains(genre, StringComparer.Ordinal))
            .Select(e => (e.Film, Rows: e.Rows.Where(r => city is null || r.Cinema.City == city).ToList()))
            .Where(e => e.Rows.Count > 0 && (cinema is null || e.Rows.Any(r => r.Cinema.Slug == cinema)))
            .Select(e => new FilmListItem(e.Film, e.Rows.Count));
        items = sort == FilmListQuery.ByDuration
            ? items.OrderByDescending(i => i.Film.DurationMinutes ?? 0).ThenBy(i => i.Film.Title, byName)
            : items.OrderBy(i => i.Film.Title, byName);

        return new FilmList([.. items], genres, cities, options, new FilmListQuery(genre, city, cinema, sort));
    }
}
