using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Films;
using CinePosto.Web.Filters;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc;

namespace CinePosto.Web.Pages;

/// <summary>
/// The home, drawn here: featured films (hero), day bar, "Tra poco vicino a te", the films of the day around the city of
/// the zone, and the nearest cinemas. The rules are in <see cref="HomeModel"/>; /js/home.js only turns the slides of the
/// hero and keeps the states of the start times right while the page stays open.
/// </summary>
public sealed class IndexModel(CatalogClient catalog, Translations translations, WebSettings settings, TimeProvider clock)
    : SitePageModel(catalog, translations, settings)
{
    // The values of "fascia". "originale" is of the addresses of before, when the language was one of its values.
    private const string Afternoon = "pomeriggio";
    private const string Evening = "sera";
    private const string OriginalBand = "originale";

    // The value of "lingua", as on the page of a film.
    private const string Original = "VO";

    // Where the filters lead: the films, not the top of the page.
    private const string FilmsAnchor = "#in-sala";

    public override string PageName => "home";

    public override string? Section => "home";

    /// <summary>The day shown.</summary>
    public DateOnly Date { get; private set; }

    /// <summary>The day shown when nobody asks for one.</summary>
    public DateOnly DefaultDate { get; private set; }

    /// <summary>"Vedi tutti i film": the page of the films on the day shown.</summary>
    public string FilmsUrl => Date == DefaultDate ? "/film" : $"/film?giorno={Iso(Date)}";

    /// <summary>Now, in Rome.</summary>
    public RomeNow Now { get; private set; }

    /// <summary>The days of the bar: the week from today, plus the day shown when it is outside it (old data).</summary>
    public IReadOnlyList<DateOnly> Days { get; private set; } = [];

    /// <summary>The filters of the films.</summary>
    public HomeQuery Query { get; private set; } = new();

    /// <summary>The genres of the films of the zone on the day.</summary>
    public IReadOnlyList<string> Genres { get; private set; } = [];

    public IReadOnlyList<HeroSlide> Slides { get; private set; } = [];

    /// <summary>"Tra poco vicino a te": empty on another day, or when nothing starts soon nearby.</summary>
    public IReadOnlyList<SoonCard> Soon { get; private set; } = [];

    /// <summary>The cards of the grid, at most <see cref="HomeModel.GridLimit"/>.</summary>
    public IReadOnlyList<GridCard> Cards { get; private set; } = [];

    /// <summary>The films of the zone that pass the filters, also those beyond the grid.</summary>
    public int FilmCount { get; private set; }

    /// <summary>The films of the zone on the day, whatever the filters: without them there is nothing to filter.</summary>
    public bool ZoneHasFilms { get; private set; }

    /// <summary>"Cinema vicino a te".</summary>
    public IReadOnlyList<NearbyCinema> NearbyCinemas { get; private set; } = [];

    /// <summary>The next day with showings in the zone, when the day shown has none.</summary>
    public DateOnly? NextDate { get; private set; }

    /// <summary>The oldest last update of the cinemas shown, in Rome: what "Orari aggiornati" says.</summary>
    public (DateOnly Date, string Time)? UpdatedAt { get; private set; }

    /// <summary>True when the day shown is in the past: the data is out of date.</summary>
    public bool Stale => Date < Now.Date;

    public async Task<IActionResult> OnGetAsync(string? giorno, string? fascia, string? lingua, string[]? genere, CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        if (CatalogUnavailable)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        Now = RomeClock.Now(clock);

        try
        {
            IReadOnlyList<CalendarInfo> calendar = await Catalog.GetCalendarAsync(cancellationToken);
            List<DateOnly> daysWithShowings = [.. calendar.Select(d => ParseDay(d.Date)).OfType<DateOnly>()];
            DefaultDate = RomeClock.DefaultDay(daysWithShowings, Now.Date);
            Date = ParseDay(giorno) ?? DefaultDate;
            IReadOnlyList<DateOnly> week = RomeClock.Week(Now.Date);
            Days = week.Contains(Date) ? week : [Date, .. week];

            IReadOnlyList<CinemaInfo> cinemas = ReferencePoint is GeoPoint point
                ? await Catalog.GetCinemasAsync(cancellationToken, point)
                : Cinemas;
            IReadOnlyList<FilmInfo> films = [.. (await Catalog.GetFilmsAsync(Date, cancellationToken)).Select(f => f with { Title = DisplayTitle.Of(f.Title, Culture) })];
            IReadOnlyList<ShowingInfo> showings = await Catalog.GetShowingsAsync(Date, cancellationToken);

            // The zone is the area of the visitor. The hero falls back to every cinema when the zone has nothing.
            IReadOnlyList<CinemaInfo> zone = Area.Within(cinemas);
            IReadOnlyList<ProgrammeEntry> programme = HomeModel.DayProgramme(showings, films, zone, Date);
            IReadOnlyList<ProgrammeEntry> featured = programme.Count > 0 ? programme : HomeModel.DayProgramme(showings, films, cinemas, Date);
            Slides = [.. HomeModel.FeaturedFilms(featured, Date, Now, Culture).Select(e => HomeModel.Hero(e, Date, Now, Culture))];
            Soon = HomeModel.Soon(programme, Date, Now, Culture);

            ZoneHasFilms = programme.Count > 0;
            Genres = FilmGenres.Offered(programme.Select(e => e.Film), StringComparer.Create(Culture, ignoreCase: false));
            Query = new HomeQuery
            {
                Band = fascia switch { Afternoon => TimeBand.Afternoon, Evening => TimeBand.Evening, _ => TimeBand.All },
                OriginalOnly = lingua == Original || fascia == OriginalBand,
                Genres = FilmGenres.Known(genere ?? [], Genres),
            };
            IReadOnlyList<GridCard> cards = HomeModel.GridCards(HomeModel.Filtered(programme, Query), Date, Now, Culture);
            FilmCount = cards.Count;
            Cards = [.. cards.Take(HomeModel.GridLimit)];
            IReadOnlyList<ProgrammeEntry> everywhere = HomeModel.DayProgramme(showings, films, cinemas, Date);
            AreaFilmCount = programme.Select(e => e.Film.Id).Distinct().Count();

            // A followed cinema stays in the list, and first, even when it is out of the area.
            NearbyCinemas = HomeModel.Nearby([.. cinemas.Where(c => Area.Contains(c) || Followed.Contains(c.Slug))], everywhere, Followed, Date, Now, Culture);

            HashSet<string> inZone = [.. zone.Select(c => c.Slug)];
            NextDate = calendar
                .Select(d => (Day: ParseDay(d.Date), d.Cinemas))
                .Where(d => d.Day > Date && d.Cinemas.Any(inZone.Contains))
                .Select(d => d.Day)
                .Min();
            HashSet<string> showing = [.. programme.SelectMany(e => e.Rows).Select(r => r.Cinema.Slug)];
            DateTimeOffset? oldest = zone.Where(c => showing.Contains(c.Slug)).Select(c => c.ShowingsUpdatedAt).OfType<DateTimeOffset>().Cast<DateTimeOffset?>().Min();
            UpdatedAt = oldest is DateTimeOffset moment ? RomeClock.InRome(moment) : null;
        }
        catch (CatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        return Page();
    }

    /// <summary>The address of the home on a day, keeping the filters of the films.</summary>
    public string DayUrl(DateOnly day) => Address(day, Query);

    /// <summary>The films of the day shown, without filters.</summary>
    public string ResetUrl => FiltersUrl(new HomeQuery());

    /// <summary>The filters of "In sala": when, the original language, the genres.</summary>
    public FiltersView Filters
    {
        get
        {
            List<ActiveFilter> active = [];
            if (Query.Band != TimeBand.All)
            {
                active.Add(new(BandName(Query.Band), FiltersUrl(Query with { Band = TimeBand.All })));
            }

            if (Query.OriginalOnly)
            {
                active.Add(new(T["home.vo"], FiltersUrl(Query with { OriginalOnly = false })));
            }

            active.AddRange(Query.Genres.Select(g => new ActiveFilter(g, FiltersUrl(Query with { Genres = [.. Query.Genres.Where(o => o != g)] }))));

            List<FilterGroup> groups =
            [
                new("fascia", T["filters.when"],
                [
                    new(string.Empty, T["filters.wholeDay"], Query.Band == TimeBand.All),
                    new(Afternoon, BandName(TimeBand.Afternoon), Query.Band == TimeBand.Afternoon),
                    new(Evening, BandName(TimeBand.Evening), Query.Band == TimeBand.Evening),
                ]),
                new("lingua", T["film.filterLanguage"], [new(Original, T["home.vo"], Query.OriginalOnly)], Multiple: true),
            ];
            if (Genres.Count > 0)
            {
                groups.Add(new("genere", T["films.genre"], [.. Genres.Select(g => new FilterChoice(g, g, Query.Genres.Contains(g)))], Multiple: true));
            }

            return new FiltersView(
                new FilterBar(
                    "/" + FilmsAnchor,
                    Date == Now.Date ? [] : [("giorno", Iso(Date))],
                    groups,
                    active,
                    T.Format("filters.showFilms", ("count", FilmCount)),
                    ResetUrl),
                T);
        }
    }

    private string BandName(TimeBand band) => band == TimeBand.Evening ? T["film.evening"] : T["film.afternoon"];

    /// <summary>"Spettacoli che iniziano nelle prossime 2 ore, entro 15 km da Perugia."</summary>
    public string SoonLead => T.Format("home.soonLead", ("hours", HomeModel.SoonMinutes / 60), ("km", HomeModel.SoonKm), ("city", City));

    /// <summary>How many of the nearby cinemas the visitor follows.</summary>
    public int FollowedNearbyCount => NearbyCinemas.Count(c => c.Followed);

    /// <summary>How many films the area has on the day shown, whatever the filters.</summary>
    public int AreaFilmCount { get; private set; }

    /// <summary>"15 film entro 30 km da Perugia" or "22 film in tutta l’Umbria": the count of the grid with its area.</summary>
    public string FilmCountText => Area.LimitKm is int km
        ? T.Format("home.filmCountWithin", ("count", FilmCount), ("km", km), ("city", City))
        : T.Format("films.count", ("count", FilmCount), ("area", AreaInline));

    /// <summary>"Tutti i 15 film a Perugia e dintorni": the link to the films of the day, a page with the same area.</summary>
    public string AllFilmsText => AreaFilmCount > 0
        ? T.Format("home.allFilmsArea", ("count", AreaFilmCount), ("area", AreaInline))
        : T["home.allFilms"];

    /// <summary>"Tra 43 minuti", or "Inizia ora".</summary>
    public string SoonText(SoonCard card) => card.Minutes == 0 ? T["home.soonNow"] : T.Format("home.soonIn", ("count", card.Minutes));

    /// <summary>What a nearby cinema has on the day shown, in one line. A cinema whose showtimes are not collected links its website instead.</summary>
    public string NearbyText(NearbyCinema card) => card switch
    {
        { FilmCount: 0 } => T.Format("home.noShowings", ("date", DayMonth(Date))),
        _ when Date != Now.Date => T.Format("home.filmsOn", ("count", card.FilmCount), ("date", DayMonth(Date))),
        { NextTime: string time } => T.Format("cinemas.todayNext", ("count", card.FilmCount), ("time", time)),
        _ => T.Format("cinemas.todayOver", ("count", card.FilmCount)),
    };

    private string FiltersUrl(HomeQuery query) => Address(Date, query) + FilmsAnchor;

    private string Address(DateOnly day, HomeQuery query) => WithQuery("/",
    [
        ("giorno", day == Now.Date ? null : Iso(day)),
        ("fascia", query.Band switch { TimeBand.Afternoon => Afternoon, TimeBand.Evening => Evening, _ => null }),
        ("lingua", query.OriginalOnly ? Original : null),
        .. query.Genres.Select(g => ("genere", (string?)g)),
    ]);

    /// <summary>Where a start time of a cinema leads: its page on the day, at the film. No start time is a purchase yet.</summary>
    public string CinemaTimeUrl(CinemaInfo cinema, FilmInfo film) =>
        $"/cinema/{Uri.EscapeDataString(cinema.Slug)}?giorno={Iso(Date)}#film-{Uri.EscapeDataString(film.Slug)}";

    /// <summary>The film page at its showtimes.</summary>
    public static string ShowtimesUrl(FilmInfo film) => $"/film/{Uri.EscapeDataString(film.Slug)}#orari";

    /// <summary>The film page.</summary>
    public static string FilmUrl(FilmInfo film) => $"/film/{Uri.EscapeDataString(film.Slug)}";

    /// <summary>"Già iniziato: 14:10" or "Già iniziati: 14:10, 14:15"; empty when nothing started.</summary>
    public string StartedText(IReadOnlyList<string> started) => started.Count == 0
        ? string.Empty
        : T.Format("home.started", ("count", started.Count), ("times", string.Join(", ", started)));

    /// <summary>The sentence above the tickets of the hero.</summary>
    public string LeadText(HeroLead lead) => lead.Kind switch
    {
        HeroLeadKind.None => T["home.leadNone"],
        HeroLeadKind.FirstAt => T.Format("home.leadFirstAt", ("time", lead.Time!), ("cinema", lead.Cinema!)),
        HeroLeadKind.NextAt => T.Format("home.leadNextAt", ("time", lead.Time!), ("cinema", lead.Cinema!)),
        _ when lead.Minutes == 0 => T.Format("home.leadNow", ("cinema", lead.Cinema!)),
        _ => T.Format("home.leadCountdown", ("count", lead.Minutes), ("cinema", lead.Cinema!)),
    };

    /// <summary>"Genre, N minutes, in N cinemas", without the parts that are not known.</summary>
    // "in 3 cinema entro 30 km", the number the page of the film has too; "in 4 cinema in Umbria" when the area is the
    // region, or when the area has no film and the hero shows the others.
    private string CinemasText(HeroSlide slide) => Area.LimitKm is int km && ZoneHasFilms
        ? T.Format("home.inCinemasWithin", ("count", slide.CinemaCount), ("km", km))
        : T.Format("home.inCinemasRegion", ("count", slide.CinemaCount));

    /// <summary>
    /// "Azione, 150 minuti, in 3 cinema entro 30 km": the genre with a capital letter, and the number of cinemas with the
    /// area it counts, the zone or, when the zone has no film, the whole region, as the page of the film counts them.
    /// </summary>
    public string HeroMeta(HeroSlide slide)
    {
        string meta = string.Join(", ", new[]
        {
            slide.Film.Genres?.FirstOrDefault(),
            slide.Film.DurationMinutes is int minutes ? T.Format("home.heroMinutes", ("count", minutes)) : null,
            CinemasText(slide),
        }.Where(p => !string.IsNullOrEmpty(p)));
        return meta.Length > 0 ? char.ToUpper(meta[0], Culture) + meta[1..] : meta;
    }

    /// <summary>"N min, in N cinemas" of a card of the grid.</summary>
    public string CardMeta(GridCard card) => string.Join(", ", new[]
    {
        card.Film.DurationMinutes is int minutes ? T.Format("film.minutes", ("n", minutes)) : null,
        T.Format("home.inCinemas", ("count", card.CinemaCount)),
    }.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>The day of the bar: "Oggi" or the short weekday.</summary>
    public string DayName(DateOnly day) => day == Now.Date ? T["date.today"] : RomeClock.ShortWeekday(day, Culture);

    /// <summary>The full name of a day for screen readers.</summary>
    public string DayLabel(DateOnly day) =>
        day == Now.Date ? T.Format("home.todayLong", ("date", RomeClock.LongDate(day, Culture))) : RomeClock.LongDate(day, Culture);

    /// <summary>"oggi, martedì 8 dicembre" or "mercoledì 9 dicembre", inside a sentence.</summary>
    public string DayInline => Date == Now.Date ? T.Format("home.todayInline", ("date", RomeClock.LongDate(Date, Culture))) : RomeClock.LongDate(Date, Culture);

    /// <summary>"22 set".</summary>
    public string DayMonth(DateOnly day) => RomeClock.DayMonth(day, Culture);

    /// <summary>"22/09/2026".</summary>
    public string FullDate(DateOnly day) => RomeClock.FullDate(day, Culture);

    /// <summary>Up to two initials of the name ("Multiplex Politeama Clarici": "MP").</summary>
    public static string Monogram(string name) => string.Concat(name
        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Where(w => char.IsLetterOrDigit(w[0]))
        .Take(2)
        .Select(w => char.ToUpperInvariant(w[0])));

    /// <summary>The home has one canonical address, whatever the day or the city shown.</summary>
    protected override string CanonicalPath => "/";

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly? ParseDay(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day) ? day : null;
}
