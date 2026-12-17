using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Films;
using CinePosto.Web.Filters;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc;

namespace CinePosto.Web.Pages;

/// <summary>
/// Every film showing on a day in the area of the visitor, drawn here, with filters by genre and cinema and three orders.
/// The filters are a form sent with GET, so every choice has its address and works without scripts.
/// </summary>
public sealed class FilmsModel(CatalogClient catalog, Translations translations, WebSettings settings, TimeProvider clock)
    : SitePageModel(catalog, translations, settings)
{
    public override string PageName => "films";

    public override string? Section => "films";

    /// <summary>The day shown, or null when the Api has no showings at all.</summary>
    public DateOnly? Date { get; private set; }

    /// <summary>The day chosen when nobody asks for one: today, or the nearest day with showings.</summary>
    public DateOnly DefaultDate { get; private set; }

    /// <summary>Now, in Rome.</summary>
    public RomeNow Now { get; private set; }

    /// <summary>The days of the bar: the week from today, plus the day shown when it is outside it (old data).</summary>
    public IReadOnlyList<DateOnly> Days { get; private set; } = [];

    public FilmList List { get; private set; } = new([], [], [], new FilmListQuery());

    public async Task<IActionResult> OnGetAsync(string? giorno, string[]? genere, string[]? cinema, string? ordina, CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        Title = PageTitle(T["page.films"]);
        if (CatalogUnavailable)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        Now = RomeClock.Now(clock);
        try
        {
            IReadOnlyList<CalendarInfo> calendar = await Catalog.GetCalendarAsync(cancellationToken);
            List<DateOnly> daysWithShowings = [.. calendar.Select(d => ParseDay(d.Date)).OfType<DateOnly>()];
            if (daysWithShowings.Count == 0)
            {
                return Page();
            }

            DefaultDate = RomeClock.DefaultDay(daysWithShowings, Now.Date);
            DateOnly date = ParseDay(giorno) ?? DefaultDate;
            Date = date;
            IReadOnlyList<DateOnly> week = RomeClock.Week(Now.Date);
            Days = week.Contains(date) ? week : [date, .. week];

            IReadOnlyList<FilmInfo> films = [.. (await Catalog.GetFilmsAsync(date, cancellationToken)).Select(f => f with { Title = DisplayTitle.Of(f.Title, Culture) })];
            IReadOnlyList<ShowingInfo> showings = await Catalog.GetShowingsAsync(date, cancellationToken);
            IReadOnlyList<CinemaInfo> cinemas = ReferencePoint is GeoPoint point ? await Catalog.GetCinemasAsync(cancellationToken, point) : Cinemas;
            List = FilmList.Build(
                films,
                showings,
                Area.Within(cinemas),
                date,
                new FilmListQuery { Genres = genere ?? [], Cinemas = cinema ?? [], Sort = ordina ?? FilmListQuery.ByTitle },
                Now,
                Culture);
        }
        catch (CatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        return Page();
    }

    /// <summary>The page on another day, keeping the filters.</summary>
    public string DayUrl(DateOnly day) => Address(day, List.Query);

    /// <summary>The page on the day shown, without filters and by title.</summary>
    public string ResetUrl => FiltersUrl(new FilmListQuery());

    /// <summary>The filters: the genres, the cinemas of the area by chain, and the order.</summary>
    public FiltersView Filters
    {
        get
        {
            FilmListQuery query = List.Query;
            List<ActiveFilter> active =
            [
                .. query.Genres.Select(g => new ActiveFilter(g, FiltersUrl(query with { Genres = [.. query.Genres.Where(o => o != g)] }))),
                .. query.Cinemas.Select(s => new ActiveFilter(CinemaName(s), FiltersUrl(query with { Cinemas = [.. query.Cinemas.Where(o => o != s)] }))),
            ];

            List<FilterGroup> groups = [];
            if (List.Genres.Count > 0)
            {
                groups.Add(new("genere", T["films.genre"], [.. List.Genres.Select(g => new FilterChoice(g, g, query.Genres.Contains(g)))], Multiple: true));
            }

            if (List.CinemaOptions.Count > 0)
            {
                groups.Add(new("cinema", T["films.cinema"], [], Multiple: true, Sections: CinemaSections(query.Cinemas)));
            }

            groups.Add(new("ordina", T["sort.label"],
                [.. FilmList.Sorts.Select(s => new FilterChoice(s == FilmListQuery.ByTitle ? string.Empty : s, SortName(s), query.Sort == s))]));

            return new FiltersView(
                new FilterBar(
                    "/film",
                    Date is DateOnly day && day != DefaultDate ? [("giorno", Iso(day))] : [],
                    groups,
                    active,
                    T.Format("filters.showFilms", ("count", List.Items.Count)),
                    ResetUrl),
                T);
        }
    }

    /// <summary>The day of the bar: "Oggi" or the short weekday.</summary>
    public string DayName(DateOnly day) => day == Now.Date ? T["date.today"] : RomeClock.ShortWeekday(day, Culture);

    /// <summary>The full name of a day for screen readers.</summary>
    public string DayLabel(DateOnly day) =>
        day == Now.Date ? T.Format("home.todayLong", ("date", RomeClock.LongDate(day, Culture))) : RomeClock.LongDate(day, Culture);

    /// <summary>
    /// The count with what it covers: "22 film in tutta l’Umbria", "3 film, Cinema Zenith", or "8 film a Perugia e dintorni,
    /// nei cinema scelti".
    /// </summary>
    public string CountText
    {
        get
        {
            int count = List.Items.Count;
            return List.Query.Cinemas switch
            {
                [] => T.Format("films.count", ("count", count), ("area", AreaInline)),
                [string slug] => T.Format("films.countCinema", ("count", count), ("cinema", CinemaName(slug))),
                _ => T.Format("films.countChosen", ("count", count), ("area", AreaInline)),
            };
        }
    }

    /// <summary>"Film in sala oggi, martedì 22 settembre".</summary>
    public string Heading(DateOnly day) => T.Format("films.heading", ("day", day == Now.Date
        ? T.Format("home.todayInline", ("date", RomeClock.LongDate(day, Culture)))
        : RomeClock.LongDate(day, Culture)));

    // "The Space", "UCI", then the others, without the chains that have no cinema in the area.
    private List<FilterSection> CinemaSections(IReadOnlyList<string> chosen)
    {
        const string theSpace = "the-space", uci = "uci";
        FilterSection Section(string title, Func<CinemaInfo, bool> isOfIt) => new(title, [.. List.CinemaOptions
            .Where(isOfIt)
            .Select(c => new FilterChoice(c.Slug, c.Name, chosen.Contains(c.Slug), c.DistanceKm is double km ? $"{c.City}, {Distance(km)}" : c.City))]);
        FilterSection[] sections =
        [
            Section(T["cinemas.chainTheSpace"], c => c.Chain == theSpace),
            Section(T["cinemas.chainUci"], c => c.Chain == uci),
            Section(T["cinemas.independents"], c => c.Chain is not (theSpace or uci)),
        ];
        return [.. sections.Where(s => s.Choices.Count > 0)];
    }

    private string SortName(string sort) => sort switch
    {
        FilmListQuery.ByTime => T["film.sortTime"],
        FilmListQuery.ByDuration => T["sort.duration"],
        _ => T["sort.title"],
    };

    private string CinemaName(string slug) => List.CinemaOptions.FirstOrDefault(c => c.Slug == slug)?.Name ?? slug;

    private string FiltersUrl(FilmListQuery query) => Address(Date ?? DefaultDate, query);

    private string Address(DateOnly day, FilmListQuery query) => WithQuery("/film",
    [
        ("giorno", day == DefaultDate ? null : Iso(day)),
        .. query.Genres.Select(g => ("genere", (string?)g)),
        .. query.Cinemas.Select(s => ("cinema", (string?)s)),
        ("ordina", query.Sort == FilmListQuery.ByTitle ? null : query.Sort),
    ]);

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly? ParseDay(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day) ? day : null;
}
