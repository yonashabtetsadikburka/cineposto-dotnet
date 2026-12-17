using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Films;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Home;

/// <summary>How a start time looks: the next one (full red), a later one (outline), or one that has started (grey).</summary>
public enum TicketState
{
    Later,
    Next,
    Past,
}

/// <summary>
/// One start time, with what its showing says (language <c>ITA</c>/<c>VO</c>, format, room) when it is known, and the
/// page of the cinema's website where its tickets are sold (<see cref="Url"/>), when the source gives one.
/// <see cref="NextDay"/> marks a start after midnight, in the night after the day shown: it starts on the day after.
/// </summary>
public sealed record Ticket(string Time, TicketState State, string? Language = null, string? Format = null, string? Room = null, string? Url = null, bool NextDay = false)
{
    /// <summary>True for a showing in the original language.</summary>
    public bool IsOriginal => Language == "VO";
}

/// <summary>The cinemas of a film on a day, each with its start times (state not decided yet).</summary>
public sealed record ProgrammeEntry(FilmInfo Film, IReadOnlyList<ProgrammeRow> Rows, bool AllOriginal);

/// <summary>A cinema and the start times of one film there.</summary>
public sealed record ProgrammeRow(CinemaInfo Cinema, IReadOnlyList<Ticket> Times);

/// <summary>A card of the grid "In sala": the next start times of the film, once each whatever the cinema.</summary>
public sealed record GridCard(FilmInfo Film, int CinemaCount, bool AllOriginal, IReadOnlyList<Ticket> Tickets, int More, bool Finished);

/// <summary>A film in the programme of a cinema.</summary>
/// <summary>
/// A film in the programme of a cinema. Its start times are split: those that already started today are only listed
/// (<see cref="TimeSplit.Started"/>); the others are tickets, of which <see cref="TimeSplit.VisibleCount"/> are shown.
/// </summary>
public sealed record BlockFilm(FilmInfo Film, TimeSplit Times, bool AllOriginal);

/// <summary>
/// The start times of a film in a cinema, as the row shows them. <see cref="Valid"/> are those still to start (all of
/// them on another day), in order; the first <see cref="VisibleCount"/> are shown, and <see cref="More"/> is the number
/// of the others, shown as one "+N" ticket. <see cref="Started"/> are those of today that have started.
/// </summary>
public sealed record TimeSplit(IReadOnlyList<Ticket> Valid, IReadOnlyList<string> Started, int VisibleCount, int More);

/// <summary>A cinema in "Programmazione per cinema", with its films of the day, or the next day that has some.</summary>
public sealed record CinemaBlock(CinemaInfo Cinema, IReadOnlyList<BlockFilm> Films, DateOnly? NextDate);

/// <summary>The sentence above the tickets of the hero.</summary>
public sealed record HeroLead(HeroLeadKind Kind, string? Time = null, int Minutes = 0, string? Cinema = null);

/// <summary>What the sentence of the hero says.</summary>
public enum HeroLeadKind
{
    /// <summary>Nothing left to start today.</summary>
    None,

    /// <summary>Another day: the first showing of that day.</summary>
    FirstAt,

    /// <summary>Today, more than two hours away: the time of the next showing.</summary>
    NextAt,

    /// <summary>Today, within two hours: the minutes to the next showing (the only gold text).</summary>
    Countdown,
}

/// <summary>The part of the day the films of the home are filtered by.</summary>
public enum TimeBand
{
    /// <summary>Every start time.</summary>
    All,

    /// <summary>Start times before 18:00.</summary>
    Afternoon,

    /// <summary>Start times from 18:00.</summary>
    Evening,
}

/// <summary>The filters of the films of the home. A film has to have one of the genres, and a time that passes the others.</summary>
public sealed record HomeQuery
{
    public TimeBand Band { get; init; }

    /// <summary>Only the showings in the original language.</summary>
    public bool OriginalOnly { get; init; }

    /// <summary>The genres chosen; empty for all.</summary>
    public IReadOnlyList<string> Genres { get; init; } = [];
}

/// <summary>A card of "Tra poco vicino a te": a film, the nearby cinema where it starts soonest, and when.</summary>
public sealed record SoonCard(FilmInfo Film, CinemaInfo Cinema, Ticket Ticket, int Minutes);

/// <summary>A card of "Cinema vicino a te": what the cinema has on the day shown, and whether the visitor follows it.</summary>
public sealed record NearbyCinema(CinemaInfo Cinema, int FilmCount, string? NextTime, bool Followed);

/// <summary>A slide of the hero: at most two cinemas, then "+ N more cinemas".</summary>
public sealed record HeroSlide(FilmInfo Film, IReadOnlyList<ProgrammeRow> Rows, int MoreCinemas, int CinemaCount, HeroLead Lead);

/// <summary>
/// The home as data: what is on a day, the state of every start time, the featured films and the programme of each
/// cinema. No HTML and no text here, so every rule can be tested. A port of <c>web/js/home-model.js</c>, with two
/// changes of the redesign: the hero shows at most <see cref="HeroRows"/> cinemas, the nearest first when a place is
/// known, and the cinema blocks are ordered by distance when it is.
/// </summary>
public static class HomeModel
{
    public const int FeaturedLimit = 5;
    public const int GridTickets = 3;
    public const int HeroRows = 2;
    public const int HeroTickets = 3;

    /// <summary>Most tickets a row of a cinema shows. With more, it shows one less and a "+N" ticket in the last place.</summary>
    public const int RowTickets = 6;

    /// <summary>A start before this minute of the day (05:00) is in the night: a cinema shows it with the evening before.</summary>
    public const int NightEndsAt = 5 * 60;

    /// <summary>Up to this many minutes the hero counts down. Further away it names the time.</summary>
    public const int CountdownLimitMinutes = 120;

    /// <summary>"Tra poco vicino a te" takes the cinemas up to this distance.</summary>
    public const double SoonKm = 15;

    /// <summary>"Tra poco vicino a te" takes the showings that start within this many minutes.</summary>
    public const int SoonMinutes = 120;

    /// <summary>Most cards of "Tra poco vicino a te".</summary>
    public const int SoonLimit = 3;

    /// <summary>Most films of the grid of the home; the others are on the Films page.</summary>
    public const int GridLimit = 16;

    /// <summary>Most cards of "Cinema vicino a te".</summary>
    public const int NearbyLimit = 6;

    /// <summary>Where the evening starts, in minutes after midnight (18:00).</summary>
    public const int EveningStartsAt = 18 * 60;

    /// <summary>True when a start time is in the band.</summary>
    public static bool InBand(Ticket ticket, TimeBand band) => band switch
    {
        TimeBand.Afternoon => RomeClock.MinutesOf(ticket.Time) < EveningStartsAt,
        TimeBand.Evening => RomeClock.MinutesOf(ticket.Time) >= EveningStartsAt,
        _ => true,
    };

    /// <summary>
    /// The programme with only the films and the start times that pass the filters. A cinema left without times goes, and
    /// so does a film left without cinemas.
    /// </summary>
    public static IReadOnlyList<ProgrammeEntry> Filtered(IReadOnlyList<ProgrammeEntry> programme, HomeQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        List<ProgrammeEntry> kept = [];
        foreach (ProgrammeEntry entry in programme.Where(e => FilmGenres.Matches(e.Film, query.Genres)))
        {
            List<ProgrammeRow> rows = [.. entry.Rows
                .Select(r => r with { Times = [.. r.Times.Where(t => InBand(t, query.Band) && (!query.OriginalOnly || t.IsOriginal))] })
                .Where(r => r.Times.Count > 0)];
            if (rows.Count > 0)
            {
                kept.Add(entry with { Rows = rows, AllOriginal = rows.SelectMany(r => r.Times).All(t => t.IsOriginal) });
            }
        }

        return kept;
    }

    /// <summary>
    /// "Tra poco vicino a te": only today, the showings that start within <see cref="SoonMinutes"/> at a cinema at most
    /// <see cref="SoonKm"/> away. One card per film, at its soonest start (then the nearest cinema); the soonest first,
    /// at most <see cref="SoonLimit"/>. A time that has started is not there.
    /// </summary>
    public static IReadOnlyList<SoonCard> Soon(IReadOnlyList<ProgrammeEntry> programme, DateOnly date, RomeNow now, CultureInfo culture)
    {
        if (date != now.Date)
        {
            return [];
        }

        StringComparer byTitle = StringComparer.Create(culture, ignoreCase: false);
        return [.. programme
            .Select(entry => entry.Rows
                .Where(r => r.Cinema.DistanceKm is double km && km <= SoonKm)
                .SelectMany(r => r.Times.Select(t => (Row: r, Ticket: t, Minutes: RomeClock.MinutesOf(t.Time) - now.Minutes)))
                .Where(x => x.Minutes >= 0 && x.Minutes <= SoonMinutes)
                .OrderBy(x => x.Minutes)
                .ThenBy(x => x.Row.Cinema.DistanceKm)
                .Select(x => new SoonCard(entry.Film, x.Row.Cinema, x.Ticket with { State = TicketState.Next }, x.Minutes))
                .FirstOrDefault())
            .OfType<SoonCard>()
            .OrderBy(c => c.Minutes)
            .ThenBy(c => c.Cinema.DistanceKm)
            .ThenBy(c => c.Film.Title, byTitle)
            .Take(SoonLimit)];
    }

    /// <summary>
    /// "Cinema vicino a te": the cinemas the visitor follows first, then the nearest, at most
    /// <see cref="NearbyLimit"/>; each with its films on the day and, today, its next start time. Without distances
    /// only the followed cinemas are there.
    /// </summary>
    public static IReadOnlyList<NearbyCinema> Nearby(
        IReadOnlyList<CinemaInfo> cinemas,
        IReadOnlyList<ProgrammeEntry> programme,
        IReadOnlySet<string> followed,
        DateOnly date,
        RomeNow now,
        CultureInfo culture)
    {
        StringComparer byName = StringComparer.Create(culture, ignoreCase: false);
        return [.. cinemas
            .Where(c => c.DistanceKm is not null || followed.Contains(c.Slug))
            .OrderBy(c => !followed.Contains(c.Slug))
            .ThenBy(c => c.DistanceKm ?? double.MaxValue)
            .ThenBy(c => c.Name, byName)
            .Take(NearbyLimit)
            .Select(cinema =>
            {
                List<ProgrammeRow> rows = [.. programme.Select(e => e.Rows.FirstOrDefault(r => r.Cinema.Slug == cinema.Slug)).OfType<ProgrammeRow>()];
                string? next = rows.SelectMany(r => r.Times)
                    .Where(t => StateOf(t.Time, date, now) != TicketState.Past)
                    .Select(t => t.Time)
                    .Order(StringComparer.Ordinal)
                    .FirstOrDefault();
                return new NearbyCinema(cinema, rows.Count, next, followed.Contains(cinema.Slug));
            })];
    }

    /// <summary>The address itself when it is a web address (http or https), else null: only those are used as links.</summary>
    public static string? WebUrl(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed) && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps)
            ? url
            : null;

    /// <summary>"Past" for a start time of today that has gone by. On any other day every time is "later".</summary>
    public static TicketState StateOf(string time, DateOnly date, RomeNow now) =>
        date == now.Date && RomeClock.MinutesOf(time) < now.Minutes ? TicketState.Past : TicketState.Later;

    /// <summary>Marks the first ticket that has not started as next. Only today has a next showing.</summary>
    public static IReadOnlyList<Ticket> MarkNext(IReadOnlyList<Ticket> tickets, DateOnly date, RomeNow now)
    {
        if (date != now.Date)
        {
            return tickets;
        }

        int index = tickets.ToList().FindIndex(t => t.State == TicketState.Later);
        return [.. tickets.Select((t, i) => i == index ? t with { State = TicketState.Next } : t)];
    }

    /// <summary>
    /// The films of a day, each with the cinemas that show it and their start times. <paramref name="city"/> keeps only
    /// the cinemas of that city; empty means all. A showing without start times does not put its film on the day.
    /// </summary>
    public static IReadOnlyList<ProgrammeEntry> DayProgramme(
        IReadOnlyList<ShowingInfo> showings,
        IReadOnlyList<FilmInfo> films,
        IReadOnlyList<CinemaInfo> cinemas,
        DateOnly date,
        string city = "")
    {
        string day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Dictionary<int, FilmInfo> filmById = films.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First());
        Dictionary<string, CinemaInfo> cinemaBySlug = cinemas.GroupBy(c => c.Slug).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        // Film, then cinema, in the order they first appear.
        List<(int FilmId, List<(string Slug, List<ShowingInfo> Showings)> Cinemas)> byFilm = [];
        foreach (ShowingInfo showing in showings)
        {
            if (showing.Date != day
                || !filmById.ContainsKey(showing.FilmId)
                || !cinemaBySlug.TryGetValue(showing.CinemaSlug, out CinemaInfo? cinema)
                || (city.Length > 0 && !string.Equals(cinema.City, city, StringComparison.Ordinal)))
            {
                continue;
            }

            int filmIndex = byFilm.FindIndex(f => f.FilmId == showing.FilmId);
            if (filmIndex < 0)
            {
                byFilm.Add((showing.FilmId, []));
                filmIndex = byFilm.Count - 1;
            }

            List<(string Slug, List<ShowingInfo> Showings)> list = byFilm[filmIndex].Cinemas;
            int cinemaIndex = list.FindIndex(c => c.Slug == showing.CinemaSlug);
            if (cinemaIndex < 0)
            {
                list.Add((showing.CinemaSlug, []));
                cinemaIndex = list.Count - 1;
            }

            list[cinemaIndex].Showings.Add(showing);
        }

        List<ProgrammeEntry> programme = [];
        foreach ((int filmId, List<(string Slug, List<ShowingInfo> Showings)> list) in byFilm)
        {
            List<ProgrammeRow> rows = [.. list
                .Select(c => new ProgrammeRow(cinemaBySlug[c.Slug], MergeTimes(c.Showings)))
                .Where(r => r.Times.Count > 0)];
            if (rows.Count == 0)
            {
                continue;
            }

            List<Ticket> all = [.. rows.SelectMany(r => r.Times)];
            programme.Add(new ProgrammeEntry(filmById[filmId], rows, all.Count > 0 && all.All(t => t.IsOriginal)));
        }

        return programme;
    }

    /// <summary>
    /// One card per film. It shows the next start times, once each whatever the number of cinemas that have them; times
    /// that have gone by are left out. Films with nothing left today go last, then by title.
    /// </summary>
    public static IReadOnlyList<GridCard> GridCards(IReadOnlyList<ProgrammeEntry> programme, DateOnly date, RomeNow now, CultureInfo culture)
    {
        StringComparer byTitle = StringComparer.Create(culture, ignoreCase: false);
        return [.. programme
            .Select(entry =>
            {
                // A time is in the original language only if every cinema that has it shows it so.
                Dictionary<string, bool> times = new(StringComparer.Ordinal);
                foreach (Ticket ticket in entry.Rows.SelectMany(r => r.Times))
                {
                    times[ticket.Time] = ticket.IsOriginal && (!times.TryGetValue(ticket.Time, out bool known) || known);
                }

                List<Ticket> upcoming = [.. times
                    .OrderBy(t => t.Key, StringComparer.Ordinal)
                    .Select(t => new Ticket(t.Key, StateOf(t.Key, date, now), t.Value ? "VO" : null))
                    .Where(t => t.State != TicketState.Past)];
                return new GridCard(
                    entry.Film,
                    entry.Rows.Count,
                    entry.AllOriginal,
                    MarkNext([.. upcoming.Take(GridTickets)], date, now),
                    Math.Max(0, upcoming.Count - GridTickets),
                    upcoming.Count == 0);
            })
            .OrderBy(card => card.Finished)
            .ThenBy(card => card.Film.Title, byTitle)];
    }

    /// <summary>
    /// One block per cinema (of the city, when one is given), with a row per film, the film that starts first at the
    /// top; films with nothing left to start come last, and equal ones in the order of their titles. No ticket is
    /// marked as next here. A cinema with nothing on the day comes last, with the next day that has something. With
    /// distances the nearest cinemas come first, else they are in the order of their names.
    /// </summary>
    public static IReadOnlyList<CinemaBlock> CinemaBlocks(
        IReadOnlyList<CinemaInfo> cinemas,
        IReadOnlyList<ProgrammeEntry> programme,
        IReadOnlyList<CalendarInfo> calendar,
        DateOnly date,
        RomeNow now,
        CultureInfo culture,
        string city = "")
    {
        StringComparer byText = StringComparer.Create(culture, ignoreCase: false);
        string day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return [.. cinemas
            .Where(c => city.Length == 0 || string.Equals(c.City, city, StringComparison.Ordinal))
            .Select(cinema =>
            {
                List<BlockFilm> films = [.. programme
                    .Select(entry => (entry.Film, Row: entry.Rows.FirstOrDefault(r => r.Cinema.Slug == cinema.Slug)))
                    .Where(x => x.Row is not null)
                    .Select(x => new BlockFilm(x.Film, SplitTimes(x.Row!.Times, date, now), x.Row.Times.All(t => t.IsOriginal)))
                    .OrderBy(f => NextStart(f.Times))
                    .ThenBy(f => f.Film.Title, byText)];
                DateOnly? next = films.Count > 0 ? null : calendar
                    .Where(d => string.CompareOrdinal(d.Date, day) > 0 && d.Cinemas.Contains(cinema.Slug, StringComparer.Ordinal))
                    .Select(d => DateOnly.ParseExact(d.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture))
                    .Order()
                    .Cast<DateOnly?>()
                    .FirstOrDefault();
                return new CinemaBlock(cinema, films, next);
            })
            .OrderBy(b => b.Films.Count == 0)
            .ThenBy(b => b.Cinema.DistanceKm ?? 0)
            .ThenBy(b => b.Cinema.Name, byText)];
    }

    // Where the first start still to come of a row falls, a night after the day counting after its evening; a row with
    // none comes after all the others.
    private static int NextStart(TimeSplit times) => times.Valid.Count == 0
        ? int.MaxValue
        : RomeClock.MinutesOf(times.Valid[0].Time) + (times.Valid[0].NextDay ? 24 * 60 : 0);

    /// <summary>
    /// The programme of a cinema page for <paramref name="date"/>: a cinema shows its starts after midnight with the
    /// evening before, so the night of the day after (starts before 05:00 of <paramref name="nextDay"/>) joins the
    /// day, marked <see cref="Ticket.NextDay"/>, and the night of the day itself leaves it (it belongs to the day
    /// before). On today a start of the night that has not started yet stays, so that no showing still to come is lost.
    /// </summary>
    public static IReadOnlyList<ProgrammeEntry> WithNight(
        IReadOnlyList<ProgrammeEntry> day,
        IReadOnlyList<ProgrammeEntry> nextDay,
        DateOnly date,
        RomeNow now)
    {
        static bool IsNight(Ticket ticket) => RomeClock.MinutesOf(ticket.Time) < NightEndsAt;

        List<(FilmInfo Film, List<(CinemaInfo Cinema, List<Ticket> Times)> Rows)> merged = [];
        List<(CinemaInfo Cinema, List<Ticket> Times)> RowsOf(FilmInfo film)
        {
            int index = merged.FindIndex(e => e.Film.Id == film.Id);
            if (index < 0)
            {
                merged.Add((film, []));
                index = merged.Count - 1;
            }

            return merged[index].Rows;
        }

        void Add(FilmInfo film, CinemaInfo cinema, IEnumerable<Ticket> tickets)
        {
            List<Ticket> list = [.. tickets];
            if (list.Count == 0)
            {
                return;
            }

            List<(CinemaInfo Cinema, List<Ticket> Times)> rows = RowsOf(film);
            int index = rows.FindIndex(r => r.Cinema.Slug == cinema.Slug);
            if (index < 0)
            {
                rows.Add((cinema, list));
            }
            else
            {
                rows[index].Times.AddRange(list);
            }
        }

        foreach (ProgrammeEntry entry in day)
        {
            foreach (ProgrammeRow row in entry.Rows)
            {
                Add(entry.Film, row.Cinema, row.Times.Where(t => !IsNight(t) || (date == now.Date && StateOf(t.Time, date, now) != TicketState.Past)));
            }
        }

        foreach (ProgrammeEntry entry in nextDay)
        {
            foreach (ProgrammeRow row in entry.Rows)
            {
                Add(entry.Film, row.Cinema, row.Times.Where(IsNight).Select(t => t with { NextDay = true }));
            }
        }

        return [.. merged
            .Where(e => e.Rows.Count > 0)
            .Select(e => new ProgrammeEntry(
                e.Film,
                [.. e.Rows.Select(r => new ProgrammeRow(r.Cinema, r.Times))],
                e.Rows.All(r => r.Times.All(t => t.IsOriginal))))];
    }

    /// <summary>
    /// Splits the start times of a row: on the day of <paramref name="now"/> (Rome), those that have started leave the
    /// tickets and are only listed; they do not count for the limit. Of the others, all are shown when they are at most
    /// <paramref name="limit"/>; with more, <paramref name="limit"/> - 1 are shown and the rest is counted. No ticket
    /// is marked as the next one: a row of a cinema has none.
    /// </summary>
    public static TimeSplit SplitTimes(IReadOnlyList<Ticket> times, DateOnly date, RomeNow now, int limit = RowTickets)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 2);
        List<string> started = [];
        List<Ticket> valid = [];
        foreach (Ticket ticket in times.OrderBy(t => t.NextDay).ThenBy(t => t.Time, StringComparer.Ordinal))
        {
            if (StateOf(ticket.Time, ticket.NextDay ? date.AddDays(1) : date, now) == TicketState.Past)
            {
                started.Add(ticket.Time);
            }
            else
            {
                valid.Add(ticket with { State = TicketState.Later });
            }
        }

        int visible = valid.Count > limit ? limit - 1 : valid.Count;
        return new TimeSplit(valid, started, visible, valid.Count - visible);
    }

    /// <summary>
    /// The featured films of a day: most screenings (a start time in a cinema) still to start, then most cinemas, then
    /// title. When nothing is left to start, all the screenings of the day are counted.
    /// </summary>
    public static IReadOnlyList<ProgrammeEntry> FeaturedFilms(IReadOnlyList<ProgrammeEntry> programme, DateOnly date, RomeNow now, CultureInfo culture, int limit = FeaturedLimit)
    {
        var counted = programme.Select(entry =>
        {
            List<Ticket> times = [.. entry.Rows.SelectMany(r => r.Times)];
            return (Entry: entry, Total: times.Count, Upcoming: times.Count(t => StateOf(t.Time, date, now) != TicketState.Past));
        }).ToList();
        bool anyUpcoming = counted.Any(c => c.Upcoming > 0);
        int Score((ProgrammeEntry Entry, int Total, int Upcoming) c) => anyUpcoming ? c.Upcoming : c.Total;
        StringComparer byTitle = StringComparer.Create(culture, ignoreCase: false);
        return [.. counted
            .Where(c => Score(c) > 0)
            .OrderByDescending(Score)
            .ThenByDescending(c => c.Entry.Rows.Count)
            .ThenBy(c => c.Entry.Film.Title, byTitle)
            .Take(limit)
            .Select(c => c.Entry)];
    }

    /// <summary>
    /// The hero of one film: at most <see cref="HeroRows"/> cinemas with their next start times. With distances the
    /// nearest come first, else the one that starts first. When nothing is left to start, the times of the day are
    /// shown as already started. The first ticket of the first row that has not started is the next one.
    /// </summary>
    public static HeroSlide Hero(ProgrammeEntry entry, DateOnly date, RomeNow now, CultureInfo culture)
    {
        StringComparer byName = StringComparer.Create(culture, ignoreCase: false);
        List<ProgrammeRow> rows = [.. entry.Rows.Select(r => r with { Times = [.. r.Times.Select(t => t with { State = StateOf(t.Time, date, now) })] })];
        List<ProgrammeRow> open = [.. rows
            .Select(r => r with { Times = [.. r.Times.Where(t => t.State != TicketState.Past)] })
            .Where(r => r.Times.Count > 0)];
        bool byDistance = rows.All(r => r.Cinema.DistanceKm is not null);
        List<ProgrammeRow> shown = [.. (open.Count > 0 ? open : rows)
            .OrderBy(r => byDistance ? r.Cinema.DistanceKm!.Value : 0)
            .ThenBy(r => r.Times[0].Time, StringComparer.Ordinal)
            .ThenBy(r => r.Cinema.Name, byName)
            .Take(HeroRows)
            .Select(r => r with { Times = [.. r.Times.Take(HeroTickets)] })];
        if (open.Count > 0)
        {
            shown[0] = shown[0] with { Times = MarkNext(shown[0].Times, date, now) };
        }

        return new HeroSlide(entry.Film, shown, entry.Rows.Count - shown.Count, entry.Rows.Count, Lead(shown, open.Count > 0, date, now));
    }

    private static HeroLead Lead(IReadOnlyList<ProgrammeRow> rows, bool hasUpcoming, DateOnly date, RomeNow now)
    {
        if (!hasUpcoming)
        {
            return new HeroLead(HeroLeadKind.None);
        }

        string cinema = rows[0].Cinema.Name;
        string time = rows[0].Times[0].Time;
        if (date != now.Date)
        {
            return new HeroLead(HeroLeadKind.FirstAt, time, Cinema: cinema);
        }

        int minutes = RomeClock.MinutesOf(time) - now.Minutes;
        return minutes <= CountdownLimitMinutes
            ? new HeroLead(HeroLeadKind.Countdown, time, minutes, cinema)
            : new HeroLead(HeroLeadKind.NextAt, time, Cinema: cinema);
    }

    // The start times of one film in one cinema on one day. A time listed by two showings (two rooms or formats) appears
    // once: it keeps a language, format or room only when both showings say the same, and the first ticket page known.
    private static IReadOnlyList<Ticket> MergeTimes(IEnumerable<ShowingInfo> showings)
    {
        Dictionary<string, Ticket> merged = new(StringComparer.Ordinal);
        foreach (ShowingInfo showing in showings)
        {
            foreach (string time in showing.Times)
            {
                Ticket ticket = new(time, TicketState.Later, showing.LanguageCode, showing.Format, showing.Room, WebUrl(showing.SourceUrl));
                merged[time] = merged.TryGetValue(time, out Ticket? known)
                    ? known with
                    {
                        Language = known.Language == ticket.Language ? known.Language : null,
                        Format = known.Format == ticket.Format ? known.Format : null,
                        Room = known.Room == ticket.Room ? known.Room : null,
                        Url = known.Url ?? ticket.Url,
                    }
                    : ticket;
            }
        }

        return [.. merged.Values.OrderBy(t => t.Time, StringComparer.Ordinal)];
    }
}
