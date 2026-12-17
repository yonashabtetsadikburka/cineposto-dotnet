using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Home;

namespace CinePosto.Web.Films;

/// <summary>What the page of the films is asked for. Null values are not set; an unknown value is ignored.</summary>
public sealed record FilmListQuery(string? Genre = null, string? Cinema = null, string Sort = FilmListQuery.ByTitle)
{
    /// <summary>The value of <c>ordina</c> that orders by title, the default.</summary>
    public const string ByTitle = "titolo";

    /// <summary>The value of <c>ordina</c> that puts the longest films first.</summary>
    public const string ByDuration = "durata";

    /// <summary>True when the visitor chose a genre or a cinema.</summary>
    public bool HasFilters => Genre is not null || Cinema is not null;
}

/// <summary>A film of the day with the number of its cinemas, after the filters.</summary>
public sealed record FilmListItem(FilmInfo Film, int CinemaCount);

/// <summary>
/// The page of the films on one day: the films that pass the filters, and what the filters offer. The cinemas given are
/// those of the area of the visitor. The query is cleaned: a genre that the day does not have, or a cinema that is not one
/// of those given, is dropped.
/// </summary>
public sealed record FilmList(
    IReadOnlyList<FilmListItem> Items,
    IReadOnlyList<string> Genres,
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

        string? genre = genres.Contains(query.Genre, StringComparer.Ordinal) ? query.Genre : null;
        IReadOnlyList<CinemaInfo> options = [.. cinemas.OrderBy(c => c.Name, byName)];
        string? cinema = options.Any(c => c.Slug == query.Cinema) ? query.Cinema : null;
        string sort = Sorts.Contains(query.Sort, StringComparer.Ordinal) ? query.Sort : FilmListQuery.ByTitle;

        IEnumerable<FilmListItem> items = day
            .Where(e => genre is null || (e.Film.Genres ?? []).Contains(genre, StringComparer.Ordinal))
            .Where(e => cinema is null || e.Rows.Any(r => r.Cinema.Slug == cinema))
            .Select(e => new FilmListItem(e.Film, e.Rows.Count));
        items = sort == FilmListQuery.ByDuration
            ? items.OrderByDescending(i => i.Film.DurationMinutes ?? 0).ThenBy(i => i.Film.Title, byName)
            : items.OrderBy(i => i.Film.Title, byName);

        return new FilmList([.. items], genres, options, new FilmListQuery(genre, cinema, sort));
    }
}
