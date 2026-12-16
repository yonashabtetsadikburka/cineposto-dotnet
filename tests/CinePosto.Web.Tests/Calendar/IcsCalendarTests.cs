using System.Text;
using CinePosto.Web.Calendar;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Tests.Calendar;

/// <summary>The iCalendar file of a reminder, against RFC 5545.</summary>
public sealed class IcsCalendarTests
{
    private static readonly DateTimeOffset Stamp = new(2026, 12, 16, 9, 5, 7, TimeSpan.Zero);

    private static CalendarEvent Event(string date = "2026-12-16", string time = "20:30", int? minutes = 151, int alarm = 60) =>
        new(
            Uid: "dune-parte-tre.uci-perugia.20261216T2030@cineposto",
            Start: RomeClock.AtRome(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), time),
            End: minutes is int m ? RomeClock.AtRome(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), time).AddMinutes(m) : null,
            Summary: "Dune - Parte tre — UCI Cinemas Perugia",
            Location: "UCI Cinemas Perugia, Via Centova, Perugia",
            Description: "Dune - Parte tre al cinema UCI Cinemas Perugia, alle 20:30.\nBiglietti: https://ucicinemas.it/film/dune",
            Url: "https://cineposto.example/film/dune-parte-tre",
            AlarmMinutes: alarm,
            AlarmText: "Dune - Parte tre alle 20:30, UCI Cinemas Perugia");

    [Fact]
    public void TheFile_HasTheCalendarTheTimeZoneTheEventAndTheAlarm_InThisOrder()
    {
        string file = IcsCalendar.Write(Event(), Stamp);

        string[] lines = Unfold(file);
        Assert.Equal(
        [
            "BEGIN:VCALENDAR",
            "VERSION:2.0",
            "PRODID:-//CinePosto//Promemoria//IT",
            "CALSCALE:GREGORIAN",
            "METHOD:PUBLISH",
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
            "BEGIN:VEVENT",
            "UID:dune-parte-tre.uci-perugia.20261216T2030@cineposto",
            "DTSTAMP:20261216T090507Z",
            "DTSTART;TZID=Europe/Rome:20261216T203000",
            "DTEND;TZID=Europe/Rome:20261216T230100",
            "SUMMARY:Dune - Parte tre — UCI Cinemas Perugia",
            "LOCATION:UCI Cinemas Perugia\\, Via Centova\\, Perugia",
            "DESCRIPTION:Dune - Parte tre al cinema UCI Cinemas Perugia\\, alle 20:30.\\nBiglietti: https://ucicinemas.it/film/dune",
            "URL:https://cineposto.example/film/dune-parte-tre",
            "BEGIN:VALARM",
            "ACTION:DISPLAY",
            "DESCRIPTION:Dune - Parte tre alle 20:30\\, UCI Cinemas Perugia",
            "TRIGGER:-PT1H",
            "END:VALARM",
            "END:VEVENT",
            "END:VCALENDAR",
        ], lines);
    }

    [Fact]
    public void EveryLine_EndsWithCrLf_AndHasAtMost75Octets_WithoutCuttingALetter()
    {
        CalendarEvent longOne = Event() with { Description = string.Concat(Enumerable.Repeat("Già è più — perché ", 20)) + "🎬 fine" };

        string file = IcsCalendar.Write(longOne, Stamp);

        Assert.EndsWith("\r\n", file, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", file.Replace("\r\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        string[] physical = file[..^2].Split("\r\n");
        Assert.All(physical, line => Assert.InRange(Encoding.UTF8.GetByteCount(line), 1, 75));
        Assert.Contains(physical, line => line.StartsWith(' '));
        // Unfolded, the text is whole again: no letter was cut in two.
        Assert.Contains("DESCRIPTION:" + IcsCalendar.Text(longOne.Description), Unfold(file));
    }

    [Theory]
    [InlineData("a;b,c\\d", "a\\;b\\,c\\\\d")]
    [InlineData("uno\r\ndue\nre", "uno\\ndue\\nre")]
    [InlineData("riga\rsola", "riga\\nsola")]
    public void AText_IsEscaped(string text, string expected)
    {
        Assert.Equal(expected, IcsCalendar.Text(text));
    }

    [Theory]
    [InlineData(60, "-PT1H")]
    [InlineData(1440, "-P1D")]
    [InlineData(0, "PT0S")]
    [InlineData(15, "-PT15M")]
    public void TheAlarm_RingsBeforeTheStart(int minutes, string trigger)
    {
        Assert.Equal(trigger, IcsCalendar.Trigger(minutes));
        Assert.Contains($"TRIGGER:{trigger}", Unfold(IcsCalendar.Write(Event(alarm: minutes), Stamp)));
    }

    [Fact]
    public void InSummer_TheTimesAreStillTheClockOfRome()
    {
        string[] lines = Unfold(IcsCalendar.Write(Event(date: "2026-07-10", time: "21:15", minutes: 100), Stamp));

        Assert.Contains("DTSTART;TZID=Europe/Rome:20260710T211500", lines);
        Assert.Contains("DTEND;TZID=Europe/Rome:20260710T225500", lines);
    }

    [Fact]
    public void AFilmThatEndsAfterTheClockGoesBack_EndsAtTheRightHour()
    {
        // 25 October 2026: at 03:00 the clocks of Rome go back to 02:00. 01:30 + 120 minutes is 02:30 (winter time).
        string[] lines = Unfold(IcsCalendar.Write(Event(date: "2026-10-25", time: "01:30", minutes: 120), Stamp));

        Assert.Contains("DTSTART;TZID=Europe/Rome:20261025T013000", lines);
        Assert.Contains("DTEND;TZID=Europe/Rome:20261025T023000", lines);
    }

    [Fact]
    public void WithoutTheLengthOfTheFilm_ThereIsNoEnd()
    {
        string[] lines = Unfold(IcsCalendar.Write(Event(minutes: null), Stamp));

        Assert.DoesNotContain(lines, l => l.StartsWith("DTEND", StringComparison.Ordinal));
    }

    // The lines of the file, with folded lines joined again (RFC 5545, 3.1).
    private static string[] Unfold(string file) => file.Replace("\r\n ", string.Empty, StringComparison.Ordinal).Split("\r\n")[..^1];
}
