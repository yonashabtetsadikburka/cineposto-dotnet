using System.Globalization;
using CinePosto.Web.Calendar;
using CinePosto.Web.Catalog;
using CinePosto.Web.Film;
using CinePosto.Web.Filters;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc;

namespace CinePosto.Web.Pages;

/// <summary>
/// One film and its showtimes, drawn here: the days, the filters (language, format, part of the day), the order and how
/// many cinemas are shown are all in the address, so each state of the page has one. An unknown slug is a real 404.
/// /js/film.js only adds "read more", "share" and keeps the states of the start times right.
/// </summary>
public sealed class FilmModel(CatalogClient catalog, Translations translations, WebSettings settings, TimeProvider clock)
    : SitePageModel(catalog, translations, settings)
{
    /// <summary>Longest description written in the head of the page.</summary>
    public const int DescriptionLength = 160;

    /// <summary>How many other films of the day are shown under the showtimes.</summary>
    public const int OtherFilmsLimit = 6;

    private readonly WebSettings _settings = settings;

    public override string PageName => "film";

    public override string? Section => "films";

    /// <summary>The film, with its title as the pages write it.</summary>
    public FilmInfo Film { get; private set; } = null!;

    /// <summary>The showtimes section.</summary>
    public FilmShowtimesView Showtimes { get; private set; } = null!;

    /// <summary>
    /// How many cinemas out of the area show the film on the day shown, whatever the filters. Without showings in the area,
    /// on the first day that has some. Zero when the area is the whole region.
    /// </summary>
    public int CinemasOutside { get; private set; }

    /// <summary>The filters and the order asked for.</summary>
    public ShowtimeQuery Query { get; private set; } = new();

    /// <summary>Now, in Rome.</summary>
    public RomeNow Now { get; private set; }

    /// <summary>Other films of the day shown, with a poster link each.</summary>
    public IReadOnlyList<FilmInfo> OtherFilms { get; private set; } = [];

    /// <summary>The schema.org data of the page (JSON-LD), already escaped for a script element.</summary>
    public string StructuredData { get; private set; } = string.Empty;

    /// <summary>The path of the page, without its query.</summary>
    public string FilmPath => $"/film/{Uri.EscapeDataString(Film.Slug)}";

    /// <summary>The YouTube video id of the trailer; null hides the button.</summary>
    public string? TrailerKey => Trailer.KeyOf(Film);

    /// <summary>The showings offered by "Promemoria nel calendario": the next four of the day, after the filters.</summary>
    public IReadOnlyList<ReminderShowing> ReminderShowings => Reminder.Candidates(Showtimes, Culture);

    /// <summary>"UCI Cinemas Perugia, 20:30": a choice of showing.</summary>
    public string ReminderChoice(ReminderShowing showing) =>
        T.Format("reminder.choice", ("cinema", showing.Cinema.Name), ("time", showing.Time));

    /// <summary>"Dune, UCI Cinemas Perugia, mercoledì 16 dicembre, dalle 20:30 alle 23:01": what the event will say.</summary>
    public string ReminderShowingText(ReminderShowing showing)
    {
        (DateTimeOffset _, DateTimeOffset? end) = Reminder.Times(showing, Film.DurationMinutes);
        (string Name, object Value)[] values =
        [
            ("film", Film.Title),
            ("cinema", showing.Cinema.Name),
            ("date", RomeClock.LongDate(showing.Date, Culture)),
            ("start", showing.Time),
            ("end", end is DateTimeOffset e ? RomeClock.InRome(e).Time : string.Empty),
        ];
        return T.Format(end is null ? "reminder.at" : "reminder.span", values);
    }

    /// <summary>"1 ora prima", "1 giorno prima", "All'inizio".</summary>
    public string AlarmName(int minutes) => T[minutes switch
    {
        0 => "reminder.alarmStart",
        1440 => "reminder.alarmDay",
        _ => "reminder.alarmHour",
    }];

    /// <summary>"un'ora prima", for the summary.</summary>
    public string AlarmText(int minutes) => T[minutes switch
    {
        0 => "reminder.alarmTextStart",
        1440 => "reminder.alarmTextDay",
        _ => "reminder.alarmTextHour",
    }];

    /// <summary>The summary of the first showing with the first alarm; the script rewrites it on every choice.</summary>
    public string ReminderSummary(ReminderShowing showing) =>
        T.Format("reminder.summary", ("showing", ReminderShowingText(showing)), ("alarm", AlarmText(Reminder.Alarms[0])));

    /// <summary>The synopsis of the cinemas, or else the one of TMDB (<see cref="SynopsisFromTmdb"/>).</summary>
    public string? Synopsis => Film.Description ?? Film.CatalogueDescription;

    /// <summary>True when the synopsis shown is the one of TMDB, which then names its source.</summary>
    public bool SynopsisFromTmdb => Film.Description is null && Film.CatalogueDescription is not null;

    /// <summary>"Trailer in italiano, da YouTube" or "Trailer in inglese, da YouTube".</summary>
    public string TrailerCaption => T[Film.TrailerLanguage == "it" ? "film.trailerItalian" : "film.trailerEnglish"];

    public async Task<IActionResult> OnGetAsync(
        string slug,
        string? giorno,
        string? lingua,
        string? formato,
        string? quando,
        string? ordina,
        string? tutti,
        CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        FilmInfo? film;
        try
        {
            film = await Catalog.GetFilmAsync(slug, cancellationToken);
        }
        catch (CatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (film is null)
        {
            return NotFound();
        }

        Film = film with { Title = DisplayTitle.Of(film.Title, Culture) };
        Slug = film.Slug;
        Title = PageTitle(Film.Title);
        Description = Shorten(film.Description);
        Now = RomeClock.Now(clock);
        Query = ShowtimeQuery.Read(lingua, formato, quando, ordina, tutti);

        try
        {
            IReadOnlyList<ShowingInfo> showings = await Catalog.GetFilmShowingsAsync(film.Id, cancellationToken);
            IReadOnlyList<CinemaInfo> cinemas = ReferencePoint is GeoPoint point ? await Catalog.GetCinemasAsync(cancellationToken, point) : Cinemas;
            Showtimes = FilmShowtimes.Build(showings, Area.Within(cinemas), ParseDay(giorno), Query, Now, Culture);

            // Every showing of the day, whatever the area and the filters, for the search engines.
            FilmShowtimesView all = FilmShowtimes.Build(showings, cinemas, Showtimes.Date, new ShowtimeQuery(), Now, Culture);
            CinemasOutside = Area.IsWholeRegion ? 0 : all.Cards.Count(c => !Area.Contains(c.Cinema));
            StructuredData = FilmStructuredData.Build(Film, FilmPath, all.Date, all.Cards, _settings.PublicBaseUrl?.ToString());

            if (Showtimes.Date is DateOnly day)
            {
                StringComparer byTitle = StringComparer.Create(Culture, ignoreCase: false);
                IReadOnlyList<FilmInfo> films = await Catalog.GetFilmsAsync(day, cancellationToken);
                IReadOnlyList<ShowingInfo> dayShowings = await Catalog.GetShowingsAsync(day, cancellationToken);
                OtherFilms = [.. HomeModel.DayProgramme(dayShowings, films, Area.Within(cinemas), day)
                    .Select(e => e.Film)
                    .Where(f => f.Id != film.Id)
                    .Select(f => f with { Title = DisplayTitle.Of(f.Title, Culture) })
                    .OrderBy(f => f.Title, byTitle)
                    .Take(OtherFilmsLimit)];
            }
        }
        catch (CatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        return Page();
    }

    /// <summary>
    /// The address of this page with the given changes to its query (null removes a value), at the showtimes. Values
    /// that are not changed are kept, so a filter keeps the day, the order and the others.
    /// </summary>
    public string Link(
        DateOnly? day = null,
        bool keepDay = true,
        string? language = "",
        string? format = "",
        string? partOfDay = "",
        string? sort = "",
        bool? showAll = null)
    {
        // "" means "unchanged" for the values; null removes them.
        List<(string Name, string? Value)> query =
        [
            ("giorno", day is DateOnly d ? Iso(d) : keepDay && Showtimes.Date is DateOnly current ? Iso(current) : null),
            ("lingua", language == string.Empty ? Query.Language : language),
            ("formato", format == string.Empty ? Query.Format : format),
            ("quando", partOfDay == string.Empty ? Query.PartOfDay : partOfDay),
            ("ordina", sort == string.Empty ? Query.Sort : sort),
            ("tutti", (showAll ?? Query.ShowAll) ? "1" : null),
        ];
        string text = string.Join('&', query.Where(p => p.Value is not null).Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value!)}"));
        return FilmPath + (text.Length > 0 ? "?" + text : string.Empty) + "#orari";
    }

    /// <summary>The page on the day shown, without filters and in the default order.</summary>
    public string ResetUrl => Link(language: null, format: null, partOfDay: null, sort: null, showAll: false);

    /// <summary>
    /// The filters: only the groups that have something to choose for this film on the day shown. With none of them there
    /// is no button.
    /// </summary>
    public FiltersView Filters
    {
        get
        {
            List<ActiveFilter> active = [];
            void Active(string? value, string removeUrl)
            {
                if (value is not null)
                {
                    active.Add(new(OptionName(value), removeUrl));
                }
            }

            Active(Query.Language, Link(language: null));
            Active(Query.Format, Link(format: null));
            Active(Query.PartOfDay, Link(partOfDay: null));

            List<FilterGroup> groups = [];
            void Group(string name, string title, string all, IReadOnlyList<string> values, string? current)
            {
                if (values.Count > 1)
                {
                    groups.Add(new(name, title, [new(string.Empty, all, current is null), .. values.Select(v => new FilterChoice(v, OptionName(v), v == current))]));
                }
            }

            Group("lingua", T["film.filterLanguage"], T["filters.everyLanguage"], Showtimes.Languages, Query.Language);
            Group("formato", T["film.filterFormat"], T["filters.everyFormat"], Showtimes.Formats, Query.Format);
            Group("quando", T["filters.when"], T["filters.wholeDay"], Showtimes.PartsOfDay, Query.PartOfDay);
            if (Showtimes.DayCinemas > 1)
            {
                // The first order is the default one, so it needs no value.
                groups.Add(new("ordina", T["film.filterSortLabel"],
                    [.. Sorts.Select((s, i) => new FilterChoice(i == 0 ? string.Empty : s, OptionName(s), Showtimes.Sort == s))]));
            }

            // What the panel does not offer stays as it is.
            (string Name, string? Value)[] fields =
            [
                ("giorno", Showtimes.Date is DateOnly day ? Iso(day) : null),
                ("lingua", Query.Language),
                ("formato", Query.Format),
                ("quando", Query.PartOfDay),
                ("ordina", Query.Sort),
                ("tutti", Query.ShowAll ? "1" : null),
            ];
            return new FiltersView(
                new FilterBar(
                    FilmPath + "#orari",
                    [.. fields.Where(f => f.Value is not null && groups.All(g => g.Field != f.Name)).Select(f => (f.Name, f.Value!))],
                    groups,
                    active,
                    T.Format("filters.showShowings", ("count", Showtimes.ShowingCount)),
                    ResetUrl),
                T);
        }
    }

    /// <summary>"152 minuti, azione, regia di Destin Daniel Cretton", without the parts that are not known.</summary>
    public string Meta => string.Join(", ", new[]
    {
        Film.DurationMinutes is int minutes ? T.Format("home.heroMinutes", ("count", minutes)) : null,
        Film.Genres is { Count: > 0 } genres ? string.Join(", ", genres) : null,
        Film.Director is string director ? T.Format("film.directedByInline", ("name", director)) : null,
    }.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>"3 cinema, 12 spettacoli a Perugia e dintorni".</summary>
    public string Summary => $"{T.Format("film.summaryCinemas", ("count", Showtimes.Cards.Count))}, {T.Format("film.summaryShowings", ("count", Showtimes.ShowingCount))} {AreaInline}";

    /// <summary>The gold line: the next showing of today, or the first one of another day.</summary>
    public string? LeadText => Showtimes.Lead switch
    {
        null => null,
        { Today: false } lead => T.Format("home.leadFirstAt", ("time", lead.Time), ("cinema", lead.Cinema)),
        { Minutes: 0 } lead => T.Format("home.leadNow", ("cinema", lead.Cinema)),
        var lead => T.Format("film.leadIn", ("duration", Duration(lead.Minutes)), ("cinema", lead.Cinema)),
    };

    /// <summary>"1 ora e 23 minuti", "45 minuti", "2 ore".</summary>
    public string Duration(int minutes)
    {
        int hours = minutes / 60, rest = minutes % 60;
        string? h = hours > 0 ? T.Format("film.hours", ("count", hours)) : null;
        string? m = rest > 0 || hours == 0 ? T.Format("film.minutesWord", ("count", rest)) : null;
        return h is not null && m is not null ? T.Format("film.durationBoth", ("hours", h), ("minutes", m)) : h ?? m!;
    }

    /// <summary>The name of a value of a filter.</summary>
    public string OptionName(string value) => value switch
    {
        "ITA" => T["film.langITA"],
        "VO" => T["film.langVO"],
        ShowtimeQuery.Morning => T["film.morning"],
        ShowtimeQuery.Afternoon => T["film.afternoon"],
        ShowtimeQuery.Evening => T["film.evening"],
        ShowtimeQuery.ByDistance => T["film.sortDistance"],
        ShowtimeQuery.ByTime => T["film.sortTime"],
        ShowtimeQuery.ByName => T["film.sortName"],
        _ => value,
    };

    /// <summary>
    /// What the time shows under it: only the language and the format that differ from those of most times of the day
    /// ("VO", "3D"). The label of the ticket always says everything.
    /// </summary>
    public string TicketMarks(Ticket ticket) => string.Join(' ', new[]
    {
        ticket.Language is string language && language != Showtimes.UsualLanguage ? (language == "VO" ? T["home.voShort"] : language) : null,
        ticket.Format is string format && format != Showtimes.UsualFormat ? format : null,
    }.OfType<string>());

    /// <summary>True when a time of the cinema has a mark, so its card says what the others are.</summary>
    public bool HasMarks(FilmCinemaCard card) => card.Tickets.Any(t => TicketMarks(t).Length > 0);

    /// <summary>"Se non indicato altrimenti: italiano, 2D.", or null when the times say neither.</summary>
    public string? UsualNote
    {
        get
        {
            string[] parts = [.. new[]
            {
                Showtimes.UsualLanguage switch { "ITA" => T["ticket.italian"], "VO" => T["ticket.vo"], _ => null },
                Showtimes.UsualFormat,
            }.OfType<string>()];
            return parts.Length == 0 ? null : T.Format("film.usualNote", ("usual", string.Join(", ", parts)));
        }
    }

    /// <summary>The name of a band of the day.</summary>
    public string BandName(string band) => band == ShowtimeQuery.Night ? T["film.night"] : OptionName(band);

    /// <summary>The orders offered: by distance only when the distances are known.</summary>
    public IReadOnlyList<string> Sorts =>
        ReferencePoint is null ? [ShowtimeQuery.ByTime, ShowtimeQuery.ByName] : [ShowtimeQuery.ByDistance, ShowtimeQuery.ByTime, ShowtimeQuery.ByName];

    /// <summary>The day of the bar: "Oggi" or the short weekday.</summary>
    public string DayName(DateOnly day) => day == Now.Date ? T["date.today"] : RomeClock.ShortWeekday(day, Culture);

    /// <summary>The full name of a day for screen readers.</summary>
    public string DayLabel(DateOnly day) =>
        day == Now.Date ? T.Format("home.todayLong", ("date", RomeClock.LongDate(day, Culture))) : RomeClock.LongDate(day, Culture);

    /// <summary>Where a start time without a ticket page leads: the cinema page on the day, at the film.</summary>
    public string CinemaTimeUrl(CinemaInfo cinema) =>
        $"/cinema/{Uri.EscapeDataString(cinema.Slug)}?giorno={Iso(Showtimes.Date ?? Now.Date)}#film-{Uri.EscapeDataString(Film.Slug)}";

    /// <summary>The text cut at a word, with an ellipsis, when it is longer than <see cref="DescriptionLength"/>.</summary>
    internal static string? Shorten(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (flat.Length <= DescriptionLength)
        {
            return flat;
        }

        int cut = flat.LastIndexOf(' ', DescriptionLength - 1);
        return string.Concat(flat.AsSpan(0, cut > 0 ? cut : DescriptionLength - 1), "…");
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly? ParseDay(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day) ? day : null;
}
