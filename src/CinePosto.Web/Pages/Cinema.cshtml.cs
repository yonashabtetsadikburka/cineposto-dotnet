using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Cinemas;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc;

namespace CinePosto.Web.Pages;

/// <summary>
/// One cinema and its programme of a day, drawn here: a row per film, the film that starts first at the top, at most six
/// tickets each, the times of today that started listed apart, and the starts after midnight of the night after the
/// day at the end of their rows (see <see cref="HomeModel.WithNight"/>). The rules are those of <see cref="HomeModel.SplitTimes"/>; /js/home.js only moves the times
/// that start while the page stays open. An unknown slug is a real 404.
/// </summary>
public sealed class CinemaModel(CatalogClient catalog, Translations translations, WebSettings settings, TimeProvider clock)
    : SitePageModel(catalog, translations, settings)
{
    private readonly WebSettings _settings = settings;

    public override string PageName => "cinema";

    public override string? Section => "cinema";

    /// <summary>The cinema, measured from the zone when it can be.</summary>
    public CinemaInfo Cinema { get; private set; } = new(string.Empty, string.Empty, string.Empty);

    /// <summary>The day shown; null when the cinema has nothing scheduled.</summary>
    public DateOnly? Date { get; private set; }

    /// <summary>Now, in Rome.</summary>
    public RomeNow Now { get; private set; }

    /// <summary>The days with showings at this cinema, from today (and the day shown, when it is older).</summary>
    public IReadOnlyList<DateOnly> Days { get; private set; } = [];

    /// <summary>The films of the day shown, and the next day with showings when it has none.</summary>
    public CinemaBlock? Block { get; private set; }

    /// <summary>The website of a cinema whose showtimes are not collected: the page sends there.</summary>
    public string? Elsewhere => Cinema.ShowtimesElsewhere is string site ? HomeModel.WebUrl(site) : null;

    /// <summary>The website of the cinema, for the small link "Biglietti sul sito del cinema".</summary>
    public string? Website => HomeModel.WebUrl(Cinema.Website);

    /// <summary>True when the visitor follows the cinema.</summary>
    public bool IsFollowed => Followed.Contains(Cinema.Slug);

    /// <summary>The JSON-LD of the cinema and of its showings of the day.</summary>
    public string StructuredData { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(string slug, string? giorno, CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        if (CatalogUnavailable)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        CinemaInfo? cinema = Cinemas.FirstOrDefault(c => string.Equals(c.Slug, slug, StringComparison.Ordinal));
        if (cinema is null)
        {
            return NotFound();
        }

        Slug = cinema.Slug;
        Title = PageTitle(cinema.Name);
        Description = T.Format(cinema.ShowtimesElsewhere is null ? "page.cinemaDescription" : "page.cinemaDescriptionNoTimes", ("name", cinema.Name), ("city", cinema.City));
        Now = RomeClock.Now(clock);

        try
        {
            if (ReferencePoint is GeoPoint point)
            {
                cinema = (await Catalog.GetCinemasAsync(cancellationToken, point)).FirstOrDefault(c => c.Slug == cinema.Slug) ?? cinema;
            }

            Cinema = cinema;
            IReadOnlyList<CalendarInfo> calendar = await Catalog.GetCalendarAsync(cancellationToken);
            List<DateOnly> days = [.. calendar
                .Where(d => d.Cinemas.Contains(cinema.Slug, StringComparer.Ordinal))
                .Select(d => ParseDay(d.Date))
                .OfType<DateOnly>()
                .Distinct()
                .Order()];
            if (days.Count == 0)
            {
                StructuredData = CinemaStructuredData.Build(cinema, CinemaPath, null, null, _settings.PublicBaseUrl?.ToString());
                return Page();
            }

            DateOnly date = ParseDay(giorno) is DateOnly asked && days.Contains(asked) ? asked : RomeClock.DefaultDay(days, Now.Date);
            Date = date;
            Days = [.. days.Where(d => d >= Now.Date || d == date)];

            IReadOnlyList<FilmInfo> films = [.. (await Catalog.GetFilmsAsync(date, cancellationToken)).Select(f => f with { Title = DisplayTitle.Of(f.Title, Culture) })];
            IReadOnlyList<ShowingInfo> showings = await Catalog.GetShowingsAsync(date, cancellationToken);
            IReadOnlyList<ProgrammeEntry> programme = HomeModel.DayProgramme(showings, films, [cinema], date);
            IReadOnlyList<ProgrammeEntry> night = [];
            DateOnly after = date.AddDays(1);
            if (days.Contains(after))
            {
                IReadOnlyList<FilmInfo> nextFilms = [.. (await Catalog.GetFilmsAsync(after, cancellationToken)).Select(f => f with { Title = DisplayTitle.Of(f.Title, Culture) })];
                night = HomeModel.DayProgramme(await Catalog.GetShowingsAsync(after, cancellationToken), nextFilms, [cinema], after);
            }

            Block = HomeModel.CinemaBlocks([cinema], HomeModel.WithNight(programme, night, date, Now), calendar, date, Now, Culture)[0];
            StructuredData = CinemaStructuredData.Build(cinema, CinemaPath, date, programme, _settings.PublicBaseUrl?.ToString());
        }
        catch (CatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        return Page();
    }

    /// <summary>The path of the page.</summary>
    public string CinemaPath => $"/cinema/{Uri.EscapeDataString(Cinema.Slug)}";

    /// <summary>The page on a day: today has no <c>giorno</c>.</summary>
    public string DayUrl(DateOnly day) => day == Now.Date ? CinemaPath : $"{CinemaPath}?giorno={Iso(day)}";

    /// <summary>The list of the cinemas of the region.</summary>
    public string? RegionUrl => Cinema.RegionSlug is string region ? $"/cinema/{region}" : null;

    /// <summary>The list of the cinemas of the city.</summary>
    public string? CityUrl => Cinema is { RegionSlug: string region, ProvinceSlug: string province, CitySlug: string city }
        ? $"/cinema/{region}/{province}/{city}"
        : null;

    /// <summary>"Cinema indipendente", "UCI" or "The Space".</summary>
    public string ChainName => Cinema.Chain switch
    {
        "uci" => T["cinemas.chainUci"],
        "the-space" => T["cinemas.chainTheSpace"],
        _ => T["cinemas.independent"],
    };

    /// <summary>"In programma oggi, martedì 22 settembre".</summary>
    public string ScheduleTitle(DateOnly date) => T.Format("cinema.scheduleTitle", ("day", date == Now.Date
        ? T.Format("home.todayInline", ("date", RomeClock.LongDate(date, Culture)))
        : RomeClock.LongDate(date, Culture)));

    /// <summary>The name of a ticket that opens the page of the cinema's website where it is sold.</summary>
    public string BuyLabel(Ticket ticket) => $"{RowTicketBase(ticket)}, {T["ticket.buyOnSite"]}";

    /// <summary>"1 già iniziato" or "3 già iniziati".</summary>
    public string StartedCount(int count) => T.Format("cinema.startedCount", ("count", count));

    /// <summary>What a ticket says without its state; a start after midnight names its day ("dopo mezzanotte, venerdì 18 dicembre").</summary>
    public string RowTicketBase(Ticket ticket) => ticket.NextDay && Date is DateOnly date
        ? $"{TicketBase(ticket)}, {T.Format("cinema.afterMidnight", ("day", RomeClock.LongDate(date.AddDays(1), Culture)))}"
        : TicketBase(ticket);

    /// <summary>The short day written on a start after midnight ("ven").</summary>
    public string NextDayShort => Date is DateOnly date ? RomeClock.ShortWeekday(date.AddDays(1), Culture) : string.Empty;

    /// <summary>The real day of a start, for the script that marks the times that started: the day after for the night.</summary>
    public string TicketDate(Ticket ticket) => Date is DateOnly date ? Iso(ticket.NextDay ? date.AddDays(1) : date) : string.Empty;

    /// <summary>The day of the bar: "Oggi" or the short weekday.</summary>
    public string DayName(DateOnly day) => day == Now.Date ? T["date.today"] : RomeClock.ShortWeekday(day, Culture);

    /// <summary>The full name of a day for screen readers.</summary>
    public string DayLabel(DateOnly day) =>
        day == Now.Date ? T.Format("home.todayLong", ("date", RomeClock.LongDate(day, Culture))) : RomeClock.LongDate(day, Culture);

    /// <summary>"22 set".</summary>
    public string DayMonth(DateOnly day) => RomeClock.DayMonth(day, Culture);

    /// <summary>The length and "lingua originale" of a row, without what is not known.</summary>
    public string RowMeta(BlockFilm row) => string.Join(", ", new[]
    {
        row.Film.DurationMinutes is int minutes ? T.Format("film.minutes", ("n", minutes)) : null,
        row.AllOriginal ? T["ticket.vo"] : null,
    }.OfType<string>());

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly? ParseDay(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day) ? day : null;
}
