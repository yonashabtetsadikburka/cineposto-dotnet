using System.Globalization;
using CinePosto.Web.Calendar;
using CinePosto.Web.Catalog;
using CinePosto.Web.Film;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Tests.Calendar;

public sealed class ReminderTests
{
    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");
    private static readonly DateOnly Day = new(2026, 12, 16);

    private static readonly CinemaInfo Uci = new("uci-perugia", "UCI Cinemas Perugia", "Perugia", "Via Centova, 1", Website: "https://ucicinemas.it");
    private static readonly CinemaInfo Zenith = new("zenith", "Zenith", "Perugia", "Via Bonfigli, 11", Website: "https://zenith.example");
    private static readonly CinemaInfo Astra = new("astra", "Astra", "Gubbio");

    private static readonly Translator Texts = Translations.Load(TestSite.WebRoot()).For("it");

    [Fact]
    public void Candidates_AreTheNextFourNotStarted_ByTimeThenCinema()
    {
        FilmShowtimesView view = View(
            new FilmCinemaCard(Uci, [Ticket("14:10", TicketState.Past), Ticket("21:00"), Ticket("18:00", url: "https://ucicinemas.it/biglietti")], null),
            new FilmCinemaCard(Zenith, [Ticket("18:00"), Ticket("22:30")], null),
            new FilmCinemaCard(Astra, [Ticket("16:00"), Ticket("23:00")], null));

        IReadOnlyList<ReminderShowing> candidates = Reminder.Candidates(view, Italian);

        Assert.Equal(["astra/2026-12-16/16:00", "uci-perugia/2026-12-16/18:00", "zenith/2026-12-16/18:00", "uci-perugia/2026-12-16/21:00"], candidates.Select(c => c.Value));
        // The ticket page of the showing, else the website of the cinema, else nothing.
        Assert.Equal([null, "https://ucicinemas.it/biglietti", "https://zenith.example", "https://ucicinemas.it"], candidates.Select(c => c.TicketUrl));
    }

    [Fact]
    public void Candidates_WithoutADay_AreNone()
    {
        Assert.Empty(Reminder.Candidates(View() with { Date = null }, Italian));
    }

    [Theory]
    [InlineData("uci-perugia/2026-12-16/21:00", true)]
    [InlineData("uci-perugia/2026-12-16/21:01", false)]
    [InlineData("uci-perugia/2026-12-17/21:00", false)]
    [InlineData("zenith/2026-12-16/21:00", false)]
    [InlineData("nessuno/2026-12-16/21:00", false)]
    [InlineData("uci-perugia/16-12-2026/21:00", false)]
    [InlineData("uci-perugia/2026-12-16", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Find_AcceptsOnlyARealShowingOfTheFilm(string? value, bool found)
    {
        IReadOnlyList<ShowingInfo> showings = [new(1, "uci-perugia", "2026-12-16", ["18:00", "21:00"], SourceUrl: "https://ucicinemas.it/film/x")];

        ReminderShowing? showing = Reminder.Find(value, showings, [Uci, Zenith]);

        Assert.Equal(found, showing is not null);
        if (showing is not null)
        {
            Assert.Equal("https://ucicinemas.it/film/x", showing.TicketUrl);
        }
    }

    [Theory]
    [InlineData("60", 60)]
    [InlineData("1440", 1440)]
    [InlineData("0", 0)]
    [InlineData("30", null)]
    [InlineData("-60", null)]
    [InlineData("uno", null)]
    [InlineData(null, null)]
    public void AlarmOf_AcceptsOnlyTheThreeAlarms(string? value, int? expected)
    {
        Assert.Equal(expected, Reminder.AlarmOf(value));
    }

    [Fact]
    public void Location_SaysTheCityOnce()
    {
        Assert.Equal("UCI Cinemas Perugia, Via Centova, 1, Perugia", Reminder.Location(Uci));
        Assert.Equal("Zenith, Via Bonfigli 11, Perugia", Reminder.Location(Zenith with { Address = "Via Bonfigli 11, Perugia" }));
        Assert.Equal("Astra, Gubbio", Reminder.Location(Astra));
    }

    [Fact]
    public void TheEvent_HasAStableId_TheLengthOfTheFilm_AndTheTicketLink()
    {
        FilmInfo film = new(1, "dune-parte-tre", "Dune - Parte tre", DurationMinutes: 151);
        ReminderShowing showing = new(Uci, Day, "20:30", "https://ucicinemas.it/biglietti");

        CalendarEvent hour = Reminder.Event(film, showing, 60, Texts, "https://cineposto.example/film/dune-parte-tre");
        CalendarEvent day = Reminder.Event(film, showing, 1440, Texts, "https://cineposto.example/film/dune-parte-tre");

        // Another alarm for the same showing is the same event.
        Assert.Equal("dune-parte-tre.uci-perugia.20261216T2030@cineposto", hour.Uid);
        Assert.Equal(hour.Uid, day.Uid);
        Assert.Equal(new DateTimeOffset(2026, 12, 16, 20, 30, 0, TimeSpan.FromHours(1)), hour.Start);
        Assert.Equal(hour.Start.AddMinutes(151), hour.End);
        Assert.Equal("Dune - Parte tre — UCI Cinemas Perugia", hour.Summary);
        Assert.Equal(
            "Dune - Parte tre al cinema UCI Cinemas Perugia, alle 20:30.\nBiglietti: https://ucicinemas.it/biglietti\nScheda del film su CinePosto: https://cineposto.example/film/dune-parte-tre",
            hour.Description);
        Assert.Equal("Dune - Parte tre alle 20:30, UCI Cinemas Perugia", hour.AlarmText);
        Assert.Equal("cineposto-dune-parte-tre-20261216-2030.ics", Reminder.FileName(film, showing));
    }

    [Fact]
    public void TheGoogleAddress_OpensAFilledEvent_InUtc()
    {
        FilmInfo film = new(1, "dune-parte-tre", "Dune - Parte tre", DurationMinutes: 151);
        CalendarEvent e = Reminder.Event(film, new ReminderShowing(Uci, Day, "20:30", null), 60, Texts, "https://cineposto.example/film/dune-parte-tre");

        string url = GoogleCalendar.TemplateUrl(e);

        Assert.StartsWith("https://calendar.google.com/calendar/render?action=TEMPLATE&text=Dune%20-%20Parte%20tre%20%E2%80%94%20UCI%20Cinemas%20Perugia", url, StringComparison.Ordinal);
        Assert.Contains("&dates=20261216T193000Z/20261216T220100Z", url, StringComparison.Ordinal);
        Assert.Contains("&ctz=Europe%2FRome", url, StringComparison.Ordinal);
        Assert.Contains("&location=UCI%20Cinemas%20Perugia%2C%20Via%20Centova%2C%201%2C%20Perugia", url, StringComparison.Ordinal);
        Assert.Contains("&details=", url, StringComparison.Ordinal);
    }

    private static Ticket Ticket(string time, TicketState state = TicketState.Later, string? url = null) => new(time, state, Url: url);

    private static FilmShowtimesView View(params FilmCinemaCard[] cards) =>
        new([Day], Day, cards, cards.Length, cards.Sum(c => c.Tickets.Count), null, "orario", [], [], [], cards.Length > 0);
}
