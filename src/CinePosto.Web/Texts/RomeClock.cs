using System.Globalization;

namespace CinePosto.Web.Texts;

/// <summary>The calendar day in Rome and the minutes since its midnight (NFR-01: Rome time, whatever the server).</summary>
public readonly record struct RomeNow(DateOnly Date, int Minutes);

/// <summary>Dates as the pages need them: "now" in Rome, the days of the window, and their names in a language.</summary>
/// <remarks>The same rules as <c>web/js/dates.js</c>, so a page drawn here looks like one drawn by the script.</remarks>
public static class RomeClock
{
    /// <summary>Today and the next seven days (NFR-02).</summary>
    public const int WindowDays = 8;

    /// <summary>The time zone of Rome.</summary>
    public static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

    /// <summary>The day and the minutes since midnight in Rome at the moment the clock gives.</summary>
    public static RomeNow Now(TimeProvider clock)
    {
        DateTime local = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Rome).DateTime;
        return new RomeNow(DateOnly.FromDateTime(local), (local.Hour * 60) + local.Minute);
    }

    /// <summary>The moment, in Rome, as <c>HH:mm</c>, and its day.</summary>
    public static (DateOnly Date, string Time) InRome(DateTimeOffset moment)
    {
        DateTime local = TimeZoneInfo.ConvertTime(moment, Rome).DateTime;
        return (DateOnly.FromDateTime(local), local.ToString("HH:mm", CultureInfo.InvariantCulture));
    }

    /// <summary>The moment a showing of Rome starts, with the offset of Rome on that day (+01:00 or +02:00).</summary>
    public static DateTimeOffset AtRome(DateOnly date, string time)
    {
        DateTime local = date.ToDateTime(TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(MinutesOf(time))));
        return new DateTimeOffset(local, Rome.GetUtcOffset(local));
    }

    /// <summary>Today and the next days.</summary>
    public static IReadOnlyList<DateOnly> Week(DateOnly today) => [.. Enumerable.Range(0, WindowDays).Select(today.AddDays)];

    /// <summary>
    /// The day to open on: today if it has showings, else the next day that has some, else the most recent one. A day
    /// in the past means the data is out of date.
    /// </summary>
    public static DateOnly DefaultDay(IReadOnlyList<DateOnly> daysWithShowings, DateOnly today)
    {
        if (daysWithShowings.Count == 0 || daysWithShowings.Contains(today))
        {
            return today;
        }

        return daysWithShowings.Where(d => d > today).Order().Cast<DateOnly?>().FirstOrDefault() ?? daysWithShowings.Max();
    }

    /// <summary>The short weekday with a capital, without a dot ("Mar", "Tue").</summary>
    public static string ShortWeekday(DateOnly date, CultureInfo culture)
    {
        string name = date.ToString("ddd", culture).TrimEnd('.');
        return name.Length == 0 ? name : char.ToUpper(name[0], culture) + name[1..];
    }

    /// <summary>Weekday, day and month in words ("martedì 8 dicembre", "Tuesday, 8 December").</summary>
    public static string LongDate(DateOnly date, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return date.ToString(culture.TwoLetterISOLanguageName == "en" ? "dddd, d MMMM" : "dddd d MMMM", culture);
    }

    /// <summary>Day and short month ("22 set").</summary>
    public static string DayMonth(DateOnly date, CultureInfo culture) => date.ToString("d MMM", culture).TrimEnd('.');

    /// <summary>Numeric date in the order of the language ("22/09/2026").</summary>
    public static string FullDate(DateOnly date, CultureInfo culture) => date.ToString("dd/MM/yyyy", culture);

    /// <summary>Minutes since midnight of an <c>HH:mm</c> time.</summary>
    public static int MinutesOf(string time) =>
        TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly t) ? (t.Hour * 60) + t.Minute : 0;
}
