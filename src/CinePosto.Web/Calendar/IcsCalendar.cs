using System.Globalization;
using System.Text;

namespace CinePosto.Web.Calendar;

/// <summary>
/// Writes one event as an iCalendar file (RFC 5545): lines ended by CRLF and folded at 75 octets, text values escaped,
/// the times of Rome with the time zone Europe/Rome described in the file (VTIMEZONE), and one alarm (VALARM).
/// </summary>
public static class IcsCalendar
{
    /// <summary>The media type of the file.</summary>
    public const string ContentType = "text/calendar; charset=utf-8";

    /// <summary>The time zone of every time of the file.</summary>
    public const string TimeZoneId = "Europe/Rome";

    // At most 75 octets on a line, CRLF excluded (RFC 5545, 3.1).
    private const int MaxLineOctets = 75;

    // The rules of Rome since 1996: summer time from the last Sunday of March at 02:00 to the last Sunday of October at
    // 03:00. The same for every year a cinema can show.
    private static readonly string[] RomeTimeZone =
    [
        "BEGIN:VTIMEZONE",
        "TZID:Europe/Rome",
        "BEGIN:DAYLIGHT",
        "TZOFFSETFROM:+0100",
        "TZOFFSETTO:+0200",
        "TZNAME:CEST",
        "DTSTART:19700329T020000",
        "RRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=-1SU",
        "END:DAYLIGHT",
        "BEGIN:STANDARD",
        "TZOFFSETFROM:+0200",
        "TZOFFSETTO:+0100",
        "TZNAME:CET",
        "DTSTART:19701025T030000",
        "RRULE:FREQ=YEARLY;BYMONTH=10;BYDAY=-1SU",
        "END:STANDARD",
        "END:VTIMEZONE",
    ];

    /// <summary>The file of <paramref name="calendarEvent"/>, made at <paramref name="stamp"/>.</summary>
    public static string Write(CalendarEvent calendarEvent, DateTimeOffset stamp)
    {
        ArgumentNullException.ThrowIfNull(calendarEvent);
        List<string> lines =
        [
            "BEGIN:VCALENDAR",
            "VERSION:2.0",
            "PRODID:-//CinePosto//Promemoria//IT",
            "CALSCALE:GREGORIAN",
            "METHOD:PUBLISH",
            .. RomeTimeZone,
            "BEGIN:VEVENT",
            $"UID:{Text(calendarEvent.Uid)}",
            $"DTSTAMP:{Utc(stamp)}",
            $"DTSTART;TZID={TimeZoneId}:{Local(calendarEvent.Start)}",
        ];
        if (calendarEvent.End is DateTimeOffset end)
        {
            lines.Add($"DTEND;TZID={TimeZoneId}:{Local(end)}");
        }

        lines.Add($"SUMMARY:{Text(calendarEvent.Summary)}");
        lines.Add($"LOCATION:{Text(calendarEvent.Location)}");
        lines.Add($"DESCRIPTION:{Text(calendarEvent.Description)}");
        if (calendarEvent.Url is string url)
        {
            lines.Add($"URL:{url}");
        }

        lines.Add("BEGIN:VALARM");
        lines.Add("ACTION:DISPLAY");
        lines.Add($"DESCRIPTION:{Text(calendarEvent.AlarmText)}");
        lines.Add($"TRIGGER:{Trigger(calendarEvent.AlarmMinutes)}");
        lines.Add("END:VALARM");
        lines.Add("END:VEVENT");
        lines.Add("END:VCALENDAR");

        StringBuilder file = new();
        foreach (string line in lines)
        {
            Fold(line, file);
        }

        return file.ToString();
    }

    /// <summary>How long before the start the alarm rings: <c>-PT1H</c>, <c>-P1D</c>, <c>PT0S</c>.</summary>
    public static string Trigger(int minutesBefore) => minutesBefore switch
    {
        < 0 => throw new ArgumentOutOfRangeException(nameof(minutesBefore)),
        0 => "PT0S",
        _ when minutesBefore % 1440 == 0 => $"-P{minutesBefore / 1440}D",
        _ when minutesBefore % 60 == 0 => $"-PT{minutesBefore / 60}H",
        _ => $"-PT{minutesBefore}M",
    };

    /// <summary>A text value: backslash, semicolon, comma and line breaks escaped (RFC 5545, 3.3.11).</summary>
    public static string Text(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace(";", "\\;", StringComparison.Ordinal)
        .Replace(",", "\\,", StringComparison.Ordinal)
        .Replace("\r\n", "\n", StringComparison.Ordinal)
        .Replace("\r", "\n", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal);

    // A time of Rome, as the clock in Rome shows it: the offset is in the VTIMEZONE.
    private static string Local(DateTimeOffset moment)
    {
        DateTime rome = TimeZoneInfo.ConvertTime(moment, Texts.RomeClock.Rome).DateTime;
        return rome.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
    }

    private static string Utc(DateTimeOffset moment) => moment.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    // A line longer than 75 octets goes on, after CRLF, on lines that start with a space. A character is never cut, so a
    // letter of more than one octet (à, —) stays whole.
    private static void Fold(string line, StringBuilder file)
    {
        int octets = 0;
        int i = 0;
        while (i < line.Length)
        {
            int length = char.IsHighSurrogate(line[i]) && i + 1 < line.Length ? 2 : 1;
            int size = Encoding.UTF8.GetByteCount(line.AsSpan(i, length));
            if (octets + size > MaxLineOctets)
            {
                file.Append("\r\n ");
                octets = 1;
            }

            file.Append(line, i, length);
            octets += size;
            i += length;
        }

        file.Append("\r\n");
    }
}
