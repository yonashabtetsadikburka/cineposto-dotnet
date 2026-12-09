using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc;

namespace CinePosto.Web.Pages;

/// <summary>
/// The home, drawn here: featured films (hero), day bar, the films of the day and the programme of each cinema. The
/// rules are in <see cref="HomeModel"/>; /js/home.js only switches the slides of the hero and keeps the states of the
/// start times right while the page stays open.
/// </summary>
public sealed class IndexModel(CatalogClient catalog, Translations translations, WebSettings settings, TimeProvider clock)
    : SitePageModel(catalog, translations, settings)
{
    /// <summary>The value of <c>citta</c> that shows every city.</summary>
    public const string AllCities = "tutti";

    public override string PageName => "home";

    public override string? Section => "home";

    /// <summary>The day shown.</summary>
    public DateOnly Date { get; private set; }

    /// <summary>Now, in Rome.</summary>
    public RomeNow Now { get; private set; }

    /// <summary>The days of the bar: the week from today, plus the day shown when it is outside it (old data).</summary>
    public IReadOnlyList<DateOnly> Days { get; private set; } = [];

    /// <summary>The city of the programme (chips): empty for all.</summary>
    public string ProgrammeCity { get; private set; } = string.Empty;

    /// <summary>True when the visitor chose the city with a chip, so the links of the page keep it.</summary>
    public bool ProgrammeCityChosen { get; private set; }

    /// <summary>The cities that have cinemas, for the chips.</summary>
    public IReadOnlyList<string> ChipCities => Cities;

    public IReadOnlyList<HeroSlide> Slides { get; private set; } = [];

    public IReadOnlyList<GridCard> Cards { get; private set; } = [];

    public IReadOnlyList<CinemaBlock> Blocks { get; private set; } = [];

    /// <summary>The next day with showings in the city of the programme, when the day shown has none.</summary>
    public DateOnly? NextDate { get; private set; }

    /// <summary>The oldest last update of the cinemas shown, in Rome: what "Orari aggiornati" says.</summary>
    public (DateOnly Date, string Time)? UpdatedAt { get; private set; }

    /// <summary>True when the day shown is in the past: the data is out of date.</summary>
    public bool Stale => Date < Now.Date;

    public async Task<IActionResult> OnGetAsync(string? giorno, string? citta, CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        if (CatalogUnavailable)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        Now = RomeClock.Now(clock);
        ProgrammeCityChosen = citta == AllCities || (citta is not null && Cities.Contains(citta, StringComparer.Ordinal));
        ProgrammeCity = ProgrammeCityChosen ? (citta == AllCities ? string.Empty : citta!) : City;

        try
        {
            IReadOnlyList<CalendarInfo> calendar = await Catalog.GetCalendarAsync(cancellationToken);
            List<DateOnly> daysWithShowings = [.. calendar.Select(d => ParseDay(d.Date)).OfType<DateOnly>()];
            Date = ParseDay(giorno) ?? RomeClock.DefaultDay(daysWithShowings, Now.Date);
            IReadOnlyList<DateOnly> week = RomeClock.Week(Now.Date);
            Days = week.Contains(Date) ? week : [Date, .. week];

            IReadOnlyList<CinemaInfo> cinemas = ReferencePoint is GeoPoint point
                ? await Catalog.GetCinemasAsync(cancellationToken, point)
                : Cinemas;
            IReadOnlyList<FilmInfo> films = [.. (await Catalog.GetFilmsAsync(Date, cancellationToken)).Select(f => f with { Title = DisplayTitle.Of(f.Title, Culture) })];
            IReadOnlyList<ShowingInfo> showings = await Catalog.GetShowingsAsync(Date, cancellationToken);

            IReadOnlyList<ProgrammeEntry> programme = HomeModel.DayProgramme(showings, films, cinemas, Date, ProgrammeCity);
            Slides = [.. HomeModel.FeaturedFilms(programme, Date, Now, Culture).Select(e => HomeModel.Hero(e, Date, Now, Culture))];
            Cards = HomeModel.GridCards(programme, Date, Now, Culture);
            Blocks = HomeModel.CinemaBlocks(cinemas, programme, calendar, Date, Now, Culture, ProgrammeCity);

            HashSet<string> inCity = [.. cinemas.Where(c => ProgrammeCity.Length == 0 || c.City == ProgrammeCity).Select(c => c.Slug)];
            NextDate = calendar
                .Select(d => (Day: ParseDay(d.Date), d.Cinemas))
                .Where(d => d.Day > Date && d.Cinemas.Any(inCity.Contains))
                .Select(d => d.Day)
                .Min();
            DateTimeOffset? oldest = Blocks.Where(b => b.Films.Count > 0).Select(b => b.Cinema.ShowingsUpdatedAt).OfType<DateTimeOffset>().Cast<DateTimeOffset?>().Min();
            UpdatedAt = oldest is DateTimeOffset moment ? RomeClock.InRome(moment) : null;
        }
        catch (CatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        return Page();
    }

    /// <summary>The address of the home on a day, keeping the city of the programme when the visitor chose one.</summary>
    public string DayUrl(DateOnly day)
    {
        List<string> query = [];
        if (day != Now.Date)
        {
            query.Add($"giorno={Iso(day)}");
        }

        if (ProgrammeCityChosen)
        {
            query.Add($"citta={Uri.EscapeDataString(ProgrammeCity.Length == 0 ? AllCities : ProgrammeCity)}");
        }

        return query.Count == 0 ? "/" : "/?" + string.Join('&', query);
    }

    /// <summary>Where a start time of a cinema leads: its page on the day, at the film. No start time is a purchase yet.</summary>
    public string CinemaTimeUrl(CinemaInfo cinema, FilmInfo film) =>
        $"/cinema/{Uri.EscapeDataString(cinema.Slug)}?giorno={Iso(Date)}#film-{Uri.EscapeDataString(film.Slug)}";

    /// <summary>The film page at its showtimes.</summary>
    public static string ShowtimesUrl(FilmInfo film) => $"/film/{Uri.EscapeDataString(film.Slug)}#orari";

    /// <summary>The film page.</summary>
    public static string FilmUrl(FilmInfo film) => $"/film/{Uri.EscapeDataString(film.Slug)}";

    /// <summary>
    /// What a ticket says without its state, for screen readers ("20:30, lingua originale, 3D, Sala 4"). The script adds
    /// the state, which changes while the page is open.
    /// </summary>
    public string TicketBase(Ticket ticket)
    {
        List<string> parts = [ticket.Time];
        if (ticket.Language == "VO")
        {
            parts.Add(T["ticket.vo"]);
        }
        else if (ticket.Language == "ITA")
        {
            parts.Add(T["ticket.italian"]);
        }

        if (ticket.Format is not null)
        {
            parts.Add(ticket.Format);
        }

        if (ticket.Room is not null)
        {
            parts.Add(ticket.Room);
        }

        return string.Join(", ", parts);
    }

    /// <summary>The full name of a ticket: what it says, then its state.</summary>
    public string TicketLabel(Ticket ticket) => ticket.State switch
    {
        TicketState.Next => $"{TicketBase(ticket)}, {T["ticket.next"]}",
        TicketState.Past => $"{TicketBase(ticket)}, {T["ticket.past"]}",
        _ => TicketBase(ticket),
    };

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
    public string HeroMeta(HeroSlide slide) => string.Join(", ", new[]
    {
        slide.Film.Genres?.FirstOrDefault(),
        slide.Film.DurationMinutes is int minutes ? T.Format("home.heroMinutes", ("count", minutes)) : null,
        T.Format("home.inCinemas", ("count", slide.CinemaCount)),
    }.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>"N min, in N cinemas" of a card of the grid.</summary>
    public string CardMeta(GridCard card) => string.Join(", ", new[]
    {
        card.Film.DurationMinutes is int minutes ? T.Format("film.minutes", ("n", minutes)) : null,
        T.Format("home.inCinemas", ("count", card.CinemaCount)),
    }.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>The distance as the cards write it: one decimal under 10 km, whole kilometres above.</summary>
    public string Distance(double km) =>
        T.Format("home.distance", ("km", km < 10 ? km.ToString("0.0", Culture) : Math.Round(km).ToString("0", Culture)));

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

    /// <summary>The address of the logo of a chain, or null: then the cinema gets a monogram.</summary>
    public static string? ChainLogo(string? chain) => chain switch
    {
        "uci" => "/assets/uci.png",
        "the-space" => "/assets/the-space.jpg",
        _ => null,
    };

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
