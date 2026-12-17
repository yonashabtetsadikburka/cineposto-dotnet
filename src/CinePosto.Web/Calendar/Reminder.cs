using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Film;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Calendar;

/// <summary>A showing that can go in a calendar: a cinema, a day and a start time, and where its tickets are sold.</summary>
public sealed record ReminderShowing(CinemaInfo Cinema, DateOnly Date, string Time, string? TicketUrl)
{
    /// <summary>The value of the choice in the form: <c>cinema/2026-12-16/20:30</c>.</summary>
    public string Value => $"{Cinema.Slug}/{Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}/{Time}";
}

/// <summary>
/// The rules of "Promemoria nel calendario": which showings are offered, which alarms, and the event made from a
/// choice. No HTML here.
/// </summary>
public static class Reminder
{
    /// <summary>How many showings are offered.</summary>
    public const int Choices = 4;

    /// <summary>The alarms, in minutes before the start: one hour (the default), one day, at the start.</summary>
    public static readonly IReadOnlyList<int> Alarms = [60, 1440, 0];

    /// <summary>
    /// The first <see cref="Choices"/> showings of the day of the page, after its filters, that have not started: in the
    /// order of their start, then of the name of the cinema.
    /// </summary>
    public static IReadOnlyList<ReminderShowing> Candidates(FilmShowtimesView view, CultureInfo culture)
    {
        if (view.Date is not DateOnly date)
        {
            return [];
        }

        StringComparer byName = StringComparer.Create(culture, ignoreCase: false);
        return [.. view.Cards
            .SelectMany(card => card.Tickets
                .Where(t => t.State != TicketState.Past)
                .Select(t => new ReminderShowing(card.Cinema, date, t.Time, HomeModel.WebUrl(t.Url) ?? HomeModel.WebUrl(card.TicketsUrl) ?? HomeModel.WebUrl(card.Cinema.Website))))
            .OrderBy(s => RomeClock.MinutesOf(s.Time))
            .ThenBy(s => s.Cinema.Name, byName)
            .Take(Choices)];
    }

    /// <summary>
    /// The showing of a choice of the form (<see cref="ReminderShowing.Value"/>), when the film really has it: the cinema,
    /// the day and the time are checked against the showings of the Api. Null for anything else.
    /// </summary>
    public static ReminderShowing? Find(string? value, IReadOnlyList<ShowingInfo> showings, IReadOnlyList<CinemaInfo> cinemas)
    {
        string[] parts = (value ?? string.Empty).Split('/');
        if (parts.Length != 3
            || !DateOnly.TryParseExact(parts[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
            || !TimeOnly.TryParseExact(parts[2], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            return null;
        }

        ShowingInfo? showing = showings.FirstOrDefault(s =>
            string.Equals(s.CinemaSlug, parts[0], StringComparison.Ordinal)
            && string.Equals(s.Date, parts[1], StringComparison.Ordinal)
            && s.Times.Contains(parts[2], StringComparer.Ordinal));
        CinemaInfo? cinema = cinemas.FirstOrDefault(c => string.Equals(c.Slug, parts[0], StringComparison.Ordinal));
        return showing is null || cinema is null
            ? null
            : new ReminderShowing(cinema, date, parts[2], HomeModel.WebUrl(showing.SourceUrl) ?? HomeModel.WebUrl(cinema.Website));
    }

    /// <summary>The alarm of the form ("60", "1440" or "0"), or null when it is not one of <see cref="Alarms"/>.</summary>
    public static int? AlarmOf(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) && Alarms.Contains(minutes) ? minutes : null;

    /// <summary>The start of a showing and its end after the length of the film, when it is known.</summary>
    public static (DateTimeOffset Start, DateTimeOffset? End) Times(ReminderShowing showing, int? durationMinutes)
    {
        DateTimeOffset start = RomeClock.AtRome(showing.Date, showing.Time);
        return (start, durationMinutes is int minutes and > 0 ? start.AddMinutes(minutes) : null);
    }

    /// <summary>Where the cinema is: its name, address and city, without saying the city twice.</summary>
    public static string Location(CinemaInfo cinema)
    {
        List<string> parts = [cinema.Name];
        if (!string.IsNullOrWhiteSpace(cinema.Address))
        {
            parts.Add(cinema.Address);
        }

        if (!string.IsNullOrWhiteSpace(cinema.City) && !(cinema.Address ?? string.Empty).Contains(cinema.City, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(cinema.City);
        }

        return string.Join(", ", parts);
    }

    /// <summary>
    /// The event of a showing: stable id (film, cinema, day and time), times of Rome, place, a description with the ticket
    /// link, the page of the film (when the site has a public address), and the alarm.
    /// </summary>
    public static CalendarEvent Event(FilmInfo film, ReminderShowing showing, int alarmMinutes, Translator t, string? filmPageUrl)
    {
        (DateTimeOffset start, DateTimeOffset? end) = Times(showing, film.DurationMinutes);
        string stamp = $"{showing.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}T{showing.Time.Replace(":", string.Empty, StringComparison.Ordinal)}";
        List<string> description = [t.Format("reminder.eventWhere", ("film", film.Title), ("cinema", showing.Cinema.Name), ("time", showing.Time))];
        if (showing.TicketUrl is string tickets)
        {
            description.Add(t.Format("reminder.eventTickets", ("url", tickets)));
        }

        if (filmPageUrl is not null)
        {
            description.Add(t.Format("reminder.eventFilmPage", ("url", filmPageUrl)));
        }

        return new CalendarEvent(
            Uid: $"{film.Slug}.{showing.Cinema.Slug}.{stamp}@cineposto",
            Start: start,
            End: end,
            Summary: t.Format("reminder.eventTitle", ("film", film.Title), ("cinema", showing.Cinema.Name)),
            Location: Location(showing.Cinema),
            Description: string.Join("\n", description),
            Url: filmPageUrl,
            AlarmMinutes: alarmMinutes,
            AlarmText: t.Format("reminder.alarmText", ("film", film.Title), ("time", showing.Time), ("cinema", showing.Cinema.Name)));
    }

    /// <summary>The name of the file: <c>cineposto-film-20261216-2030.ics</c>.</summary>
    public static string FileName(FilmInfo film, ReminderShowing showing) =>
        $"cineposto-{film.Slug}-{showing.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{showing.Time.Replace(":", string.Empty, StringComparison.Ordinal)}.ics";
}
