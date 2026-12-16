using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Film;

/// <summary>The filters and the order of the showtimes of a film page, as the address carries them.</summary>
/// <param name="Language"><c>ITA</c> or <c>VO</c>, or null for both.</param>
/// <param name="Format"><c>2D</c> or <c>3D</c>, or null for both.</param>
/// <param name="PartOfDay"><c>mattina</c>, <c>pomeriggio</c> or <c>sera</c>, or null for the whole day.</param>
/// <param name="Sort"><c>distanza</c>, <c>orario</c> or <c>nome</c>, or null for the default.</param>
/// <param name="ShowAll">True to show every cinema, not only the first <see cref="FilmShowtimes.FirstCinemas"/>.</param>
public sealed record ShowtimeQuery(string? Language = null, string? Format = null, string? PartOfDay = null, string? Sort = null, bool ShowAll = false)
{
    public const string Morning = "mattina";
    public const string Afternoon = "pomeriggio";
    public const string Evening = "sera";

    /// <summary>Not a filter: the fourth band of the times, from 23:00 (and the times after midnight).</summary>
    public const string Night = "notte";

    public const string ByDistance = "distanza";
    public const string ByTime = "orario";
    public const string ByName = "nome";

    /// <summary>
    /// Reads the query of the address. A value that is not one of the known ones is ignored, so an old or hand-made
    /// address still shows the page.
    /// </summary>
    public static ShowtimeQuery Read(string? language, string? format, string? partOfDay, string? sort, string? all) => new(
        language is "ITA" or "VO" ? language : null,
        format is "2D" or "3D" ? format : null,
        partOfDay is Morning or Afternoon or Evening ? partOfDay : null,
        sort is ByDistance or ByTime or ByName ? sort : null,
        all == "1");

    /// <summary>True when a filter (not the order, not "show all") is set.</summary>
    public bool HasFilters => Language is not null || Format is not null || PartOfDay is not null;
}

/// <summary>A cinema with the showtimes of the film there on the day, after the filters.</summary>
public sealed record FilmCinemaCard(CinemaInfo Cinema, IReadOnlyList<Ticket> Tickets, string? TicketsUrl);

/// <summary>The times of a cinema that start in one band of the day: "Mattina", "Pomeriggio", "Sera" or "Notte".</summary>
public sealed record TicketBand(string Band, IReadOnlyList<Ticket> Tickets);

/// <summary>The first showing still to come on the day (after the filters), or the first of another day.</summary>
public sealed record FilmLead(bool Today, string Time, int Minutes, string Cinema);

/// <summary>The showtimes section of a film page.</summary>
public sealed record FilmShowtimesView(
    IReadOnlyList<DateOnly> Days,
    DateOnly? Date,
    IReadOnlyList<FilmCinemaCard> Cards,
    int VisibleCards,
    int ShowingCount,
    FilmLead? Lead,
    string Sort,
    IReadOnlyList<string> Languages,
    IReadOnlyList<string> Formats,
    IReadOnlyList<string> PartsOfDay,
    bool DayHasShowings,
    string? UsualLanguage = null,
    string? UsualFormat = null);

/// <summary>
/// The rules of the showtimes of a film page: the days of the film, the filters (language, format, part of the day), the
/// order of the cinemas and how many are shown. The server applies them, so every state of the section has an address.
/// No HTML and no text here.
/// </summary>
public static class FilmShowtimes
{
    /// <summary>How many cinemas are shown before "Show N more cinemas".</summary>
    public const int FirstCinemas = 3;

    /// <summary>A cinema with more times than this has them grouped by band of the day.</summary>
    public const int UngroupedTickets = 6;

    /// <summary>
    /// The band of a time, to group many times: before 13:00 the morning, before 18:00 the afternoon, before 23:00 the
    /// evening, then the night, which also has the times after midnight (up to 04:59) that close the day of a cinema.
    /// </summary>
    public static string BandOf(string time) => RomeClock.MinutesOf(time) switch
    {
        < 5 * 60 => ShowtimeQuery.Night,
        < 13 * 60 => ShowtimeQuery.Morning,
        < 18 * 60 => ShowtimeQuery.Afternoon,
        < 23 * 60 => ShowtimeQuery.Evening,
        _ => ShowtimeQuery.Night,
    };

    /// <summary>
    /// The times of a cinema as the page groups them: one group without a band up to <see cref="UngroupedTickets"/>
    /// times, else a group per band, in the order of the day.
    /// </summary>
    public static IReadOnlyList<TicketBand> Bands(IReadOnlyList<Ticket> tickets)
    {
        if (tickets.Count <= UngroupedTickets)
        {
            return [new TicketBand(string.Empty, tickets)];
        }

        string[] order = [ShowtimeQuery.Morning, ShowtimeQuery.Afternoon, ShowtimeQuery.Evening, ShowtimeQuery.Night];
        return [.. order
            .Select(band => new TicketBand(band, [.. tickets.Where(t => BandOf(t.Time) == band)]))
            .Where(group => group.Tickets.Count > 0)];
    }

    /// <summary>The next order of the button "Ordina", in a cycle through the orders offered.</summary>
    public static string NextSort(string sort, IReadOnlyList<string> sorts)
    {
        int index = -1;
        for (int i = 0; i < sorts.Count; i++)
        {
            if (sorts[i] == sort)
            {
                index = i;
            }
        }

        return sorts.Count == 0 ? sort : sorts[(index + 1) % sorts.Count];
    }

    // The value most of the times of the day have (the first in order on a tie), or null when none has one.
    private static string? Usual(IEnumerable<string?> values) => values
        .OfType<string>()
        .GroupBy(v => v, StringComparer.Ordinal)
        .OrderByDescending(g => g.Count())
        .ThenBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => g.Key)
        .FirstOrDefault();

    /// <summary>A showing that starts before 13:00 is in the morning, before 18:00 in the afternoon, else in the evening.</summary>
    public static string PartOfDay(string time) => RomeClock.MinutesOf(time) switch
    {
        < 13 * 60 => ShowtimeQuery.Morning,
        < 18 * 60 => ShowtimeQuery.Afternoon,
        _ => ShowtimeQuery.Evening,
    };

    /// <summary>
    /// Builds the section. <paramref name="day"/> is the day asked for; when the film has no showing then (or none was
    /// asked) the day is today if the film is on, else its next day, else its last one. The order defaults to the
    /// distance when the cinemas have one, else to the next time.
    /// </summary>
    public static FilmShowtimesView Build(
        IReadOnlyList<ShowingInfo> showings,
        IReadOnlyList<CinemaInfo> cinemas,
        DateOnly? day,
        ShowtimeQuery query,
        RomeNow now,
        CultureInfo culture)
    {
        Dictionary<string, CinemaInfo> cinemaBySlug = cinemas.GroupBy(c => c.Slug).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        List<(DateOnly Date, ShowingInfo Showing)> known = [.. showings
            .Where(s => s.Times.Count > 0 && cinemaBySlug.ContainsKey(s.CinemaSlug))
            .Select(s => (Date: ParseDay(s.Date), Showing: s))
            .Where(x => x.Date is not null)
            .Select(x => (x.Date!.Value, x.Showing))];

        List<DateOnly> days = [.. known.Select(x => x.Date).Distinct().Order()];
        bool hasDistance = cinemas.Count > 0 && cinemas.All(c => c.DistanceKm is not null);
        string sort = query.Sort == ShowtimeQuery.ByDistance && !hasDistance ? ShowtimeQuery.ByTime
            : query.Sort ?? (hasDistance ? ShowtimeQuery.ByDistance : ShowtimeQuery.ByTime);
        if (days.Count == 0)
        {
            return new FilmShowtimesView([], null, [], 0, 0, null, sort, [], [], [], false);
        }

        DateOnly date = day is DateOnly asked && days.Contains(asked) ? asked : RomeClock.DefaultDay(days, now.Date);

        // Every start time of the day, with what its showing says; the same time in two rooms is two showtimes.
        List<(CinemaInfo Cinema, Ticket Ticket, string? Url)> all = [.. known
            .Where(x => x.Date == date)
            .SelectMany(x => x.Showing.Times.Select(time => (
                Cinema: cinemaBySlug[x.Showing.CinemaSlug],
                Ticket: new Ticket(time, HomeModel.StateOf(time, date, now), x.Showing.LanguageCode, x.Showing.Format, x.Showing.Room, HomeModel.WebUrl(x.Showing.SourceUrl)),
                Url: HomeModel.WebUrl(x.Showing.SourceUrl))))];

        // A filter offers its values only when the day has more than one, or when it is set (so that it can be removed).
        IReadOnlyList<string> Options(Func<Ticket, string?> value, string? set) =>
            [.. all.Select(x => value(x.Ticket)).OfType<string>().Append(set).OfType<string>().Distinct().Order(StringComparer.Ordinal)];
        IReadOnlyList<string> languages = Options(t => t.Language, query.Language);
        IReadOnlyList<string> formats = Options(t => t.Format, query.Format);
        IReadOnlyList<string> parts = [.. new[] { ShowtimeQuery.Morning, ShowtimeQuery.Afternoon, ShowtimeQuery.Evening }
            .Where(p => p == query.PartOfDay || all.Any(x => PartOfDay(x.Ticket.Time) == p))];

        List<FilmCinemaCard> cards = [.. all
            .Where(x => (query.Language is null || x.Ticket.Language == query.Language)
                && (query.Format is null || x.Ticket.Format == query.Format)
                && (query.PartOfDay is null || PartOfDay(x.Ticket.Time) == query.PartOfDay))
            .GroupBy(x => x.Cinema.Slug, StringComparer.Ordinal)
            .Select(g => new FilmCinemaCard(
                g.First().Cinema,
                [.. g.Select(x => x.Ticket).OrderBy(t => t.Time, StringComparer.Ordinal).ThenBy(t => t.Room, StringComparer.Ordinal)],
                g.Select(x => x.Url).FirstOrDefault(u => u is not null) ?? HomeModel.WebUrl(g.First().Cinema.Website)))];

        // The next showing of all the cinemas shown is the only "next" ticket of the page.
        FilmLead? lead = null;
        var first = cards
            .SelectMany(c => c.Tickets.Select(t => (Card: c, Ticket: t)))
            .Where(x => x.Ticket.State != TicketState.Past)
            .OrderBy(x => x.Ticket.Time, StringComparer.Ordinal)
            .ThenBy(x => x.Card.Cinema.DistanceKm ?? 0)
            .ThenBy(x => x.Card.Cinema.Name, StringComparer.Create(culture, ignoreCase: false))
            .Select(x => ((FilmCinemaCard Card, Ticket Ticket)?)x)
            .FirstOrDefault();
        if (first is (FilmCinemaCard nextCard, Ticket nextTicket))
        {
            bool today = date == now.Date;
            lead = new FilmLead(today, nextTicket.Time, today ? RomeClock.MinutesOf(nextTicket.Time) - now.Minutes : 0, nextCard.Cinema.Name);
            if (today)
            {
                int index = cards.IndexOf(nextCard);
                cards[index] = nextCard with
                {
                    Tickets = [.. nextCard.Tickets.Select(t => ReferenceEquals(t, nextTicket) ? t with { State = TicketState.Next } : t)],
                };
            }
        }

        StringComparer byName = StringComparer.Create(culture, ignoreCase: false);
        // The next time of a cinema; one with nothing left today goes last when sorting by time.
        string NextTime(FilmCinemaCard card) => card.Tickets.FirstOrDefault(t => t.State != TicketState.Past)?.Time ?? "99:99";
        IEnumerable<FilmCinemaCard> ordered = sort switch
        {
            ShowtimeQuery.ByDistance => cards.OrderBy(c => c.Cinema.DistanceKm ?? double.MaxValue).ThenBy(c => c.Cinema.Name, byName),
            ShowtimeQuery.ByName => cards.OrderBy(c => c.Cinema.Name, byName),
            _ => cards.OrderBy(NextTime, StringComparer.Ordinal).ThenBy(c => c.Cinema.Name, byName),
        };
        List<FilmCinemaCard> sorted = [.. ordered];

        return new FilmShowtimesView(
            days,
            date,
            sorted,
            query.ShowAll ? sorted.Count : Math.Min(FirstCinemas, sorted.Count),
            sorted.Sum(c => c.Tickets.Count),
            lead,
            sort,
            languages.Count > 1 || query.Language is not null ? languages : [],
            formats.Count > 1 || query.Format is not null ? formats : [],
            parts.Count > 1 || query.PartOfDay is not null ? parts : [],
            all.Count > 0,
            Usual(all.Select(x => x.Ticket.Language)),
            Usual(all.Select(x => x.Ticket.Format)));
    }

    private static DateOnly? ParseDay(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day) ? day : null;
}
