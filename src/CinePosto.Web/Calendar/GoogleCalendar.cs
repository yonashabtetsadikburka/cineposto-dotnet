using System.Globalization;

namespace CinePosto.Web.Calendar;

/// <summary>
/// The address that opens a new event in Google Calendar, filled in (action=TEMPLATE). Google asks the visitor to save
/// it: nothing is sent before. An alarm cannot be given this way: the calendar uses its own default reminders.
/// </summary>
public static class GoogleCalendar
{
    // Allowed as a target of the form of the reminder in SecurityHeaders.ContentSecurityPolicy.
    internal const string Base = "https://calendar.google.com/calendar/render";

    /// <summary>The address of <paramref name="calendarEvent"/>. Without an end the event ends when it starts.</summary>
    public static string TemplateUrl(CalendarEvent calendarEvent)
    {
        ArgumentNullException.ThrowIfNull(calendarEvent);
        string dates = $"{Utc(calendarEvent.Start)}/{Utc(calendarEvent.End ?? calendarEvent.Start)}";
        string details = calendarEvent.Url is string url ? $"{calendarEvent.Description}\n{url}" : calendarEvent.Description;
        return $"{Base}?action=TEMPLATE"
            + $"&text={Uri.EscapeDataString(calendarEvent.Summary)}"
            + $"&dates={dates}"
            + $"&ctz={Uri.EscapeDataString(IcsCalendar.TimeZoneId)}"
            + $"&location={Uri.EscapeDataString(calendarEvent.Location)}"
            + $"&details={Uri.EscapeDataString(details)}";
    }

    private static string Utc(DateTimeOffset moment) => moment.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
}
