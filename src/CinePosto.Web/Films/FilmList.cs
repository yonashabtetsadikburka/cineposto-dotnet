using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Films;

/// <summary>What the page of the films is asked for. A film has to have one of the genres, and to be at one of the cinemas.</summary>
public sealed record FilmListQuery
{
    /// <summary>The value of <c>ordina</c> that orders by title, the default.</summary>
    public const string ByTitle = "titolo";

    /// <summary>The value of <c>ordina</c> that puts first the film that starts first.</summary>
    public const string ByTime = "orario";

    /// <summary>The value of <c>ordina</c> that puts the shortest films first.</summary>
    public const string ByDuration = "durata";

    /// <summary>The genres chosen; empty for all.</summary>
    public IReadOnlyList<string> Genres { get; init; } = [];

    /// <summary>The slugs of the cinemas chosen; empty for all.</summary>
    public IReadOnlyList<string> Cinemas { get; init; } = [];

    public string Sort { get; init; } = ByTitle;

    /// <summary>True when the visitor chose a genre or a cinema.</summary>
    public bool HasFilters => Genres.Count > 0 || Cinemas.Count > 0;
}

/// <summary>
/// A film of the day with the number of its cinemas in the area, and its next start time at the cinemas chosen (the first
/// one on another day; null when they have all started).
/// </summary>
public sealed record FilmListItem(FilmInfo Film, int CinemaCount, string? NextTime);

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
    public static readonly IReadOnlyList<string> Sorts = [FilmListQuery.ByTitle, FilmListQuery.ByTime, FilmListQuery.ByDuration];

    public static FilmList Build(
        IReadOnlyList<FilmInfo> films,
        IReadOnlyList<ShowingInfo> showings,
        IReadOnlyList<CinemaInfo> cinemas,
        DateOnly date,
        FilmListQuery query,
        RomeNow now,
        CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(query);
        StringComparer byName = StringComparer.Create(culture, ignoreCase: false);
        IReadOnlyList<ProgrammeEntry> day = HomeModel.DayProgramme(showings, films, cinemas, date);

        IReadOnlyList<string> genres = FilmGenres.Offered(day.Select(e => e.Film), byName);
        // The nearest first when the distances are known, else by name.
        IReadOnlyList<CinemaInfo> options = [.. cinemas.OrderBy(c => c.DistanceKm ?? double.MaxValue).ThenBy(c => c.Name, byName)];
        FilmListQuery clean = new()
        {
            Genres = FilmGenres.Known(query.Genres, genres),
            Cinemas = [.. options.Select(c => c.Slug).Where(s => query.Cinemas.Contains(s, StringComparer.Ordinal))],
            Sort = Sorts.Contains(query.Sort, StringComparer.Ordinal) ? query.Sort : FilmListQuery.ByTitle,
        };
        HashSet<string> chosen = new(clean.Cinemas, StringComparer.Ordinal);

        IEnumerable<FilmListItem> items = day
            .Where(e => FilmGenres.Matches(e.Film, clean.Genres))
            .Select(e => (Entry: e, Rows: e.Rows.Where(r => chosen.Count == 0 || chosen.Contains(r.Cinema.Slug)).ToList()))
            .Where(x => x.Rows.Count > 0)
            .Select(x => new FilmListItem(x.Entry.Film, x.Entry.Rows.Count, NextTime(x.Rows, date, now)));
        items = clean.Sort switch
        {
            // What has nothing left to start comes last, and so does a film whose length is not known.
            FilmListQuery.ByTime => items.OrderBy(i => i.NextTime is null).ThenBy(i => i.NextTime, StringComparer.Ordinal).ThenBy(i => i.Film.Title, byName),
            FilmListQuery.ByDuration => items.OrderBy(i => i.Film.DurationMinutes ?? int.MaxValue).ThenBy(i => i.Film.Title, byName),
            _ => items.OrderBy(i => i.Film.Title, byName),
        };

        return new FilmList([.. items], genres, options, clean);
    }

    private static string? NextTime(IEnumerable<ProgrammeRow> rows, DateOnly date, RomeNow now) => rows
        .SelectMany(r => r.Times)
        .Select(t => t.Time)
        .Where(time => HomeModel.StateOf(time, date, now) != TicketState.Past)
        .Order(StringComparer.Ordinal)
        .FirstOrDefault();
}
