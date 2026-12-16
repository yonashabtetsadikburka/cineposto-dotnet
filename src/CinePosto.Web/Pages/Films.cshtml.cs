using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Films;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc;

namespace CinePosto.Web.Pages;

/// <summary>
/// Every film showing on a day, drawn here, with filters by genre, city and cinema and two orders. The filters are a
/// form sent with GET, so every choice has its address and works without scripts.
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

    public FilmList List { get; private set; } = new([], [], [], [], new FilmListQuery());

    public async Task<IActionResult> OnGetAsync(string? giorno, string? genere, string? citta, string? cinema, string? ordina, CancellationToken cancellationToken)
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
            List = FilmList.Build(films, showings, Cinemas, date, new FilmListQuery(Blank(genere), Blank(citta), Blank(cinema), Blank(ordina) ?? FilmListQuery.ByTitle), Culture);
        }
        catch (CatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        return Page();
    }

    /// <summary>The page on another day, keeping the filters.</summary>
    public string DayUrl(DateOnly day) => Address(day, List.Query);

    /// <summary>The page on the day shown, with other filters.</summary>
    public string FiltersUrl(FilmListQuery query) => Address(Date ?? DefaultDate, query);

    /// <summary>The value of <c>giorno</c> sent by the form: none on the default day.</summary>
    public string? DayField => Date is DateOnly day && day != DefaultDate ? Iso(day) : null;

    /// <summary>The name of an order.</summary>
    public string SortName(string sort) => sort == FilmListQuery.ByDuration ? T["sort.duration"] : T["sort.title"];

    /// <summary>The name of the cinema chosen, for its chip.</summary>
    public string CinemaName(string slug) => Cinemas.FirstOrDefault(c => c.Slug == slug)?.Name ?? slug;

    /// <summary>The day of the bar: "Oggi" or the short weekday.</summary>
    public string DayName(DateOnly day) => day == Now.Date ? T["date.today"] : RomeClock.ShortWeekday(day, Culture);

    /// <summary>The full name of a day for screen readers.</summary>
    public string DayLabel(DateOnly day) =>
        day == Now.Date ? T.Format("home.todayLong", ("date", RomeClock.LongDate(day, Culture))) : RomeClock.LongDate(day, Culture);

    /// <summary>"Film in sala oggi, martedì 22 settembre".</summary>
    /// <summary>
    /// The count with the area it covers: "22 film in tutta l'Umbria", "8 film a Perugia", or "3 film, Cinema Zenith".
    /// </summary>
    public string CountText
    {
        get
        {
            int count = List.Items.Count;
            if (List.Query.Cinema is string slug && Cinemas.FirstOrDefault(c => c.Slug == slug) is { } cinema)
            {
                return T.Format("films.countCinema", ("count", count), ("cinema", cinema.Name));
            }

            return List.Query.City is string city
                ? T.Format("films.countCity", ("count", count), ("city", city))
                : T.Format("films.countRegion", ("count", count));
        }
    }

    public string Heading(DateOnly day) => T.Format("films.heading", ("day", day == Now.Date
        ? T.Format("home.todayInline", ("date", RomeClock.LongDate(day, Culture)))
        : RomeClock.LongDate(day, Culture)));

    private string Address(DateOnly day, FilmListQuery query)
    {
        (string Name, string? Value)[] fields =
        [
            ("giorno", day == DefaultDate ? null : Iso(day)),
            ("genere", query.Genre),
            ("citta", query.City),
            ("cinema", query.Cinema),
            ("ordina", query.Sort == FilmListQuery.ByTitle ? null : query.Sort),
        ];
        string text = string.Join('&', fields.Where(f => f.Value is not null).Select(f => $"{f.Name}={Uri.EscapeDataString(f.Value!)}"));
        return text.Length == 0 ? "/film" : $"/film?{text}";
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly? ParseDay(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day) ? day : null;
}
