using System.Globalization;
using System.Text.RegularExpressions;
using CinePosto.Domain.Models;

namespace CinePosto.Connectors.Pages;

/// <summary>The steps that the connectors of cinema websites share once the films are read.</summary>
internal static partial class FilmList
{
    /// <summary>Keeps the showings of the given days, and the films that still have one. No days means all of them.</summary>
    public static List<ScrapedFilm> KeepDays(IEnumerable<ScrapedFilm> films, IReadOnlyList<DateOnly>? dates) => dates is null || dates.Count == 0
        ? [.. films]
        : [.. films.Select(film => film with { Showings = [.. film.Showings.Where(s => dates.Contains(s.Date))] }).Where(film => film.Showings.Count > 0)];

    /// <summary>
    /// Makes one film of those with the same title, which a website repeats: the first one counts, and the others complete
    /// it and add their start times.
    /// </summary>
    public static IReadOnlyList<ScrapedFilm> Merge(IEnumerable<ScrapedFilm> films) =>
        [.. films.GroupBy(film => film.TitleNormalized, StringComparer.Ordinal).Select(same => same.Aggregate(Complete))];

    /// <summary>
    /// Makes one film of those with the same title, as <see cref="Merge"/> does, with one link for all its showings: the
    /// first one that the cards of the film have.
    /// </summary>
    public static IReadOnlyList<ScrapedFilm> MergeWithOneLink(IEnumerable<ScrapedFilm> films) =>
    [
        .. films.GroupBy(film => film.TitleNormalized, StringComparer.Ordinal).Select(same =>
        {
            string? link = same.SelectMany(film => film.Showings).Select(s => s.SourceUrl).FirstOrDefault(url => url is not null);
            ScrapedFilm merged = same.Aggregate(Complete);
            return merged with { Showings = [.. merged.Showings.Select(s => s with { SourceUrl = link })] };
        }),
    ];

    /// <summary>The days of the run, or the eight days from today when none are given.</summary>
    public static IReadOnlyList<DateOnly> DaysOf(DateOnly today, IReadOnlyList<DateOnly>? dates) =>
        dates is { Count: > 0 } ? dates : [.. Enumerable.Range(0, 8).Select(today.AddDays)];

    /// <summary>The day of the week of an Italian abbreviation such as <c>LUN</c> or <c>dom</c>.</summary>
    public static DayOfWeek Weekday(string abbreviation) => abbreviation.ToUpperInvariant() switch
    {
        "LUN" => DayOfWeek.Monday,
        "MAR" => DayOfWeek.Tuesday,
        "MER" => DayOfWeek.Wednesday,
        "GIO" => DayOfWeek.Thursday,
        "VEN" => DayOfWeek.Friday,
        "SAB" => DayOfWeek.Saturday,
        "DOM" => DayOfWeek.Sunday,
        _ => throw new ArgumentOutOfRangeException(nameof(abbreviation), abbreviation, "Not an Italian weekday."),
    };

    /// <summary>Points the showings that have no link of their own to the page they were read from.</summary>
    public static IReadOnlyList<ScrapedFilm> WithLinks(IEnumerable<ScrapedFilm> films, string pageUrl) =>
        [.. films.Select(film => film with { Showings = [.. film.Showings.Select(s => s with { SourceUrl = s.SourceUrl ?? pageUrl })] })];

    /// <summary>One showing per day, in order, with its start times in order and without repetitions.</summary>
    public static IReadOnlyList<ScrapedShowing> Showings(string cinemaSlug, IEnumerable<(DateOnly Date, TimeOnly Time)> starts, string? sourceUrl) =>
    [
        .. starts.GroupBy(start => start.Date).OrderBy(day => day.Key).Select(day => new ScrapedShowing
        {
            CinemaSlug = cinemaSlug,
            Date = day.Key,
            Times = [.. day.Select(start => start.Time).Distinct().Order()],
            SourceUrl = sourceUrl,
        }),
    ];

    /// <summary>Reads a start time written as <c>21:00</c> or <c>16.30</c>. Any other text gives <see langword="null"/>.</summary>
    public static TimeOnly? ReadTime(string text)
    {
        Match match = Time().Match(text.Trim());
        if (!match.Success)
        {
            return null;
        }

        int hour = int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture);
        int minute = int.Parse(match.Groups[2].ValueSpan, CultureInfo.InvariantCulture);
        return hour > 23 || minute > 59 ? null : new TimeOnly(hour, minute);
    }

    private static ScrapedFilm Complete(ScrapedFilm film, ScrapedFilm other) => film with
    {
        Poster = film.Poster ?? other.Poster,
        Description = film.Description ?? other.Description,
        Genres = film.Genres.Count > 0 ? film.Genres : other.Genres,
        DurationMinutes = film.DurationMinutes ?? other.DurationMinutes,
        Director = film.Director ?? other.Director,
        Showings =
        [
            .. film.Showings.Concat(other.Showings).GroupBy(s => s.Date).OrderBy(day => day.Key)
                .Select(day => day.First() with
                {
                    Times = [.. day.SelectMany(s => s.Times).Distinct().Order()],
                    SourceUrl = day.Select(s => s.SourceUrl).FirstOrDefault(url => url is not null),
                }),
        ],
    };

    // Original Python: _TIME_RE = re.compile(r"^(\d{1,2})[:.](\d{2})$")
    [GeneratedRegex("^([0-9]{1,2})[:.]([0-9]{2})$")]
    private static partial Regex Time();
}
