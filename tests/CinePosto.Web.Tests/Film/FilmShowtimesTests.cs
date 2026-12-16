using System.Globalization;
using System.Text.Json;
using CinePosto.Web.Catalog;
using CinePosto.Web.Film;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Tests.Film;

public sealed class FilmShowtimesTests
{
    private static readonly DateOnly Today = new(2026, 11, 28);
    private static readonly DateOnly Tomorrow = new(2026, 11, 29);

    // 14:37 in Rome, as in the mockup.
    private static readonly RomeNow Now = new(Today, (14 * 60) + 37);

    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");

    private static readonly CinemaInfo Uno = new("uno", "Cinema Uno", "Perugia", Website: "https://uno.example");
    private static readonly CinemaInfo Due = new("due", "Cinema Due", "Terni");
    private static readonly CinemaInfo Tre = new("tre", "Cinema Tre", "Foligno");
    private static readonly CinemaInfo Quattro = new("quattro", "Cinema Quattro", "Spoleto");
    private static readonly IReadOnlyList<CinemaInfo> Cinemas = [Uno, Due, Tre, Quattro];

    private static readonly IReadOnlyList<ShowingInfo> Showings =
    [
        Show("uno", Today, ["10:30", "14:30", "17:30"], "ITA", "2D", "Sala 3", "https://uno.example/film"),
        Show("uno", Today, ["20:30"], "VO", "2D", "Sala 5"),
        Show("due", Today, ["16:00", "21:30"], "ITA", "3D", null),
        Show("tre", Today, ["18:10"], "ITA", null, null, "javascript:alert(1)"),
        Show("quattro", Today, ["22:00"], null, null, null),
        Show("uno", Tomorrow, ["15:10"], "ITA", "2D", null),
    ];

    [Fact]
    public void TheDays_AreThoseOfTheFilm_AndTodayIsShownFirst()
    {
        FilmShowtimesView view = Build();

        Assert.Equal([Today, Tomorrow], view.Days);
        Assert.Equal(Today, view.Date);
        Assert.Equal(Tomorrow, Build(day: Tomorrow).Date);
        // A day without showings of the film falls back to the default one.
        Assert.Equal(Today, Build(day: new DateOnly(2026, 12, 25)).Date);
    }

    [Fact]
    public void AfterTheLastDay_TheLastDayIsShown_AndAFilmWithoutShowingsHasNoDay()
    {
        Assert.Equal(Tomorrow, Build(now: new RomeNow(new DateOnly(2026, 12, 1), 600)).Date);

        FilmShowtimesView none = FilmShowtimes.Build([], Cinemas, null, new ShowtimeQuery(), Now, Italian);
        Assert.Null(none.Date);
        Assert.Empty(none.Cards);
    }

    [Fact]
    public void Today_TheEarliestTimeStillToCome_IsTheOnlyNextOne_AndStartedTimesStayGrey()
    {
        FilmShowtimesView view = Build();

        List<Ticket> tickets = [.. view.Cards.SelectMany(c => c.Tickets)];
        // 10:30 and 14:30 have started at 14:37: the next one is 16:00 at Cinema Due, 83 minutes away.
        Ticket next = Assert.Single(tickets, t => t.State == TicketState.Next);
        Assert.Equal("16:00", next.Time);
        Assert.Equal([TicketState.Past, TicketState.Past], tickets.Where(t => t.Time is "10:30" or "14:30").Select(t => t.State));
        Assert.Equal(new FilmLead(true, "16:00", 83, "Cinema Due"), view.Lead);
    }

    [Fact]
    public void OnAnotherDay_NoTimeIsPastOrNext_AndTheLeadNamesTheFirstShowing()
    {
        FilmShowtimesView view = Build(day: Tomorrow);

        Assert.All(view.Cards.SelectMany(c => c.Tickets), t => Assert.Equal(TicketState.Later, t.State));
        Assert.Equal(new FilmLead(false, "15:10", 0, "Cinema Uno"), view.Lead);
    }

    [Fact]
    public void LateInTheDay_ThereIsNoLead()
    {
        Assert.Null(Build(now: new RomeNow(Today, (23 * 60) + 30)).Lead);
    }

    [Fact]
    public void TheFilters_KeepOnlyTheMatchingTimes_AndTheCount()
    {
        FilmShowtimesView vo = Build(new ShowtimeQuery(Language: "VO"));
        FilmCinemaCard only = Assert.Single(vo.Cards);
        Assert.Equal(["20:30"], only.Tickets.Select(t => t.Time));
        Assert.Equal(1, vo.ShowingCount);

        FilmShowtimesView threeD = Build(new ShowtimeQuery(Format: "3D"));
        Assert.Equal(["due"], threeD.Cards.Select(c => c.Cinema.Slug));

        FilmShowtimesView morning = Build(new ShowtimeQuery(PartOfDay: ShowtimeQuery.Morning));
        Assert.Equal(["10:30"], morning.Cards.SelectMany(c => c.Tickets).Select(t => t.Time));

        // A time without a language never matches a language filter.
        Assert.DoesNotContain("quattro", Build(new ShowtimeQuery(Language: "ITA")).Cards.Select(c => c.Cinema.Slug));
    }

    [Fact]
    public void FiltersThatMatchNothing_LeaveNoCard_ButTheDayStillHasShowings()
    {
        FilmShowtimesView view = Build(new ShowtimeQuery(Language: "VO", Format: "3D"));

        Assert.Empty(view.Cards);
        Assert.True(view.DayHasShowings);
        Assert.Null(view.Lead);
    }

    [Fact]
    public void AFilterOffersOnlyTheValuesOfTheDay_AndOnlyWhenThereIsAChoice()
    {
        FilmShowtimesView view = Build();

        Assert.Equal(["ITA", "VO"], view.Languages);
        Assert.Equal(["2D", "3D"], view.Formats);
        Assert.Equal([ShowtimeQuery.Morning, ShowtimeQuery.Afternoon, ShowtimeQuery.Evening], view.PartsOfDay);

        // Tomorrow has one language and one format: nothing to choose.
        FilmShowtimesView tomorrow = Build(day: Tomorrow);
        Assert.Empty(tomorrow.Languages);
        Assert.Empty(tomorrow.Formats);

        // A filter that is set stays visible, so that it can be removed.
        Assert.Equal(["ITA"], Build(new ShowtimeQuery(Language: "ITA"), day: Tomorrow).Languages);
    }

    [Fact]
    public void ByDefault_TheCinemasAreInTheOrderOfTheirNextTime_AndThoseWithNothingLeftGoLast()
    {
        FilmShowtimesView view = Build(now: new RomeNow(Today, (16 * 60) + 30));

        // uno: 17:30, tre: 18:10, due: 21:30, quattro: 22:00.
        Assert.Equal(["uno", "tre", "due", "quattro"], view.Cards.Select(c => c.Cinema.Slug));
        Assert.Equal(ShowtimeQuery.ByTime, view.Sort);
    }

    [Fact]
    public void WithDistances_TheNearestComeFirstByDefault_AndTheOtherOrdersStillWork()
    {
        CinemaInfo[] measured = [Uno with { DistanceKm = 30 }, Due with { DistanceKm = 2 }, Tre with { DistanceKm = 12 }, Quattro with { DistanceKm = 50 }];

        FilmShowtimesView near = FilmShowtimes.Build(Showings, measured, null, new ShowtimeQuery(), Now, Italian);
        Assert.Equal(["due", "tre", "uno", "quattro"], near.Cards.Select(c => c.Cinema.Slug));
        Assert.Equal(ShowtimeQuery.ByDistance, near.Sort);

        FilmShowtimesView byName = FilmShowtimes.Build(Showings, measured, null, new ShowtimeQuery(Sort: ShowtimeQuery.ByName), Now, Italian);
        Assert.Equal(["Cinema Due", "Cinema Quattro", "Cinema Tre", "Cinema Uno"], byName.Cards.Select(c => c.Cinema.Name));
    }

    [Fact]
    public void ByDistance_WithoutDistances_IsByTime()
    {
        Assert.Equal(ShowtimeQuery.ByTime, Build(new ShowtimeQuery(Sort: ShowtimeQuery.ByDistance)).Sort);
    }

    [Fact]
    public void TheFirstThreeCinemasAreShown_OrAllOfThemWhenAsked()
    {
        Assert.Equal((4, 3), (Build().Cards.Count, Build().VisibleCards));
        Assert.Equal(4, Build(new ShowtimeQuery(ShowAll: true)).VisibleCards);
        Assert.Equal(1, Build(new ShowtimeQuery(Language: "VO")).VisibleCards);
    }

    [Fact]
    public void TheTicketsLink_IsTheFilmPageOfTheCinema_ElseItsWebsite_AndOnlyAWebAddress()
    {
        Dictionary<string, string?> urls = Build().Cards.ToDictionary(c => c.Cinema.Slug, c => c.TicketsUrl);

        Assert.Equal("https://uno.example/film", urls["uno"]);
        Assert.Null(urls["due"]);
        Assert.Null(urls["tre"]);
    }

    [Theory]
    [InlineData("ITA", "3D", "sera", "nome", "1", "ITA", "3D", "sera", "nome", true)]
    [InlineData("ita", "4D", "notte", "prezzo", "yes", null, null, null, null, false)]
    [InlineData(null, null, null, null, null, null, null, null, null, false)]
    public void Read_KeepsOnlyKnownValues(string? language, string? format, string? part, string? sort, string? all, string? eLanguage, string? eFormat, string? ePart, string? eSort, bool eAll)
    {
        Assert.Equal(new ShowtimeQuery(eLanguage, eFormat, ePart, eSort, eAll), ShowtimeQuery.Read(language, format, part, sort, all));
    }

    [Theory]
    [InlineData("10:00", ShowtimeQuery.Morning)]
    [InlineData("12:59", ShowtimeQuery.Morning)]
    [InlineData("13:00", ShowtimeQuery.Afternoon)]
    [InlineData("17:59", ShowtimeQuery.Afternoon)]
    [InlineData("18:00", ShowtimeQuery.Evening)]
    [InlineData("23:30", ShowtimeQuery.Evening)]
    public void PartOfDay_CutsAt13And18(string time, string part)
    {
        Assert.Equal(part, FilmShowtimes.PartOfDay(time));
    }

    [Theory]
    [InlineData("00:30", "notte")]
    [InlineData("04:59", "notte")]
    [InlineData("05:00", "mattina")]
    [InlineData("12:59", "mattina")]
    [InlineData("13:00", "pomeriggio")]
    [InlineData("17:59", "pomeriggio")]
    [InlineData("18:00", "sera")]
    [InlineData("22:59", "sera")]
    [InlineData("23:00", "notte")]
    public void ATime_IsInItsBandOfTheDay(string time, string band)
    {
        Assert.Equal(band, FilmShowtimes.BandOf(time));
    }

    [Fact]
    public void UpToSixTimes_AreOneGroup_MoreAreGroupedByBand_InTheOrderOfTheDay()
    {
        Ticket[] six = [.. new[] { "10:00", "13:00", "15:00", "18:00", "20:00", "22:00" }.Select(t => new Ticket(t, TicketState.Later))];
        TicketBand single = Assert.Single(FilmShowtimes.Bands(six));
        Assert.Equal((string.Empty, 6), (single.Band, single.Tickets.Count));

        Ticket[] seven = [.. new[] { "11:00", "15:00", "17:30", "20:00", "22:30", "23:15", "00:20" }.Select(t => new Ticket(t, TicketState.Later))];
        Assert.Equal(
            ["mattina:11:00", "pomeriggio:15:00 17:30", "sera:20:00 22:30", "notte:23:15 00:20"],
            FilmShowtimes.Bands(seven).Select(b => $"{b.Band}:{string.Join(' ', b.Tickets.Select(t => t.Time))}"));
    }

    [Fact]
    public void TheOrderButton_CyclesThroughTheOrdersOffered()
    {
        string[] all = [ShowtimeQuery.ByDistance, ShowtimeQuery.ByTime, ShowtimeQuery.ByName];
        Assert.Equal(ShowtimeQuery.ByTime, FilmShowtimes.NextSort(ShowtimeQuery.ByDistance, all));
        Assert.Equal(ShowtimeQuery.ByName, FilmShowtimes.NextSort(ShowtimeQuery.ByTime, all));
        Assert.Equal(ShowtimeQuery.ByDistance, FilmShowtimes.NextSort(ShowtimeQuery.ByName, all));
        Assert.Equal(ShowtimeQuery.ByTime, FilmShowtimes.NextSort(ShowtimeQuery.ByName, [ShowtimeQuery.ByTime, ShowtimeQuery.ByName]));
        Assert.Equal(ShowtimeQuery.ByTime, FilmShowtimes.NextSort(ShowtimeQuery.ByDistance, [ShowtimeQuery.ByTime, ShowtimeQuery.ByName]));
    }

    [Fact]
    public void TheUsualLanguageAndFormat_AreThoseOfMostTimesOfTheDay_WhateverTheFilters()
    {
        // Today: ITA 5 times, VO once; 2D 4 times, 3D twice.
        FilmShowtimesView view = Build(new ShowtimeQuery(Format: "3D"));
        Assert.Equal(("ITA", "2D"), (view.UsualLanguage, view.UsualFormat));
    }

    [Fact]
    public void OnATie_TheNextTime_IsAtTheNearestCinema()
    {
        CinemaInfo far = new("far", "Cinema Lontano", "Terni", DistanceKm: 60);
        CinemaInfo near = new("near", "Cinema Vicino", "Perugia", DistanceKm: 2);
        FilmShowtimesView view = FilmShowtimes.Build(
            [Show("far", Today, ["16:00"], "ITA", "2D", null), Show("near", Today, ["16:00"], "ITA", "2D", null)],
            [far, near], null, new ShowtimeQuery(Sort: ShowtimeQuery.ByName), Now, Italian);

        FilmCinemaCard next = Assert.Single(view.Cards, c => c.Tickets.Any(t => t.State == TicketState.Next));
        Assert.Equal("near", next.Cinema.Slug);
        Assert.Equal("Cinema Vicino", view.Lead!.Cinema);
    }

    private static FilmShowtimesView Build(ShowtimeQuery? query = null, DateOnly? day = null, RomeNow? now = null) =>
        FilmShowtimes.Build(Showings, Cinemas, day, query ?? new ShowtimeQuery(), now ?? Now, Italian);

    private static ShowingInfo Show(string cinema, DateOnly date, string[] times, string? language, string? format, string? room, string? url = null) =>
        new(1, cinema, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), times, language, format, room, url);
}

public sealed class FilmStructuredDataTests
{
    private static readonly FilmInfo Film = new(1, "nebbia", "Nebbia </script><b>sul Lago", "Una trama.", "https://example.test/p.jpg", null, 100, ["Giallo"], "Regia Inventata");

    [Fact]
    public void TheFilm_IsAMovie_WithOnlyTheFieldsTheSourceGives()
    {
        using JsonDocument json = JsonDocument.Parse(FilmStructuredData.Build(Film, "/film/nebbia", null, [], "https://cineposto.example/"));

        JsonElement movie = json.RootElement.GetProperty("@graph")[0];
        Assert.Equal("https://schema.org", json.RootElement.GetProperty("@context").GetString());
        Assert.Equal("Movie", movie.GetProperty("@type").GetString());
        Assert.Equal("https://cineposto.example/film/nebbia", movie.GetProperty("url").GetString());
        Assert.Equal("PT100M", movie.GetProperty("duration").GetString());
        Assert.Equal("Regia Inventata", movie.GetProperty("director").GetProperty("name").GetString());
        Assert.False(movie.TryGetProperty("image", out _) && movie.GetProperty("image").ValueKind == JsonValueKind.Null);

        FilmInfo bare = new(2, "x", "X");
        JsonElement plain = JsonDocument.Parse(FilmStructuredData.Build(bare, "/film/x", null, [], null)).RootElement.GetProperty("@graph")[0];
        Assert.Equal(["@type", "name", "url"], plain.EnumerateObject().Select(p => p.Name));
        Assert.Equal("/film/x", plain.GetProperty("url").GetString());
    }

    [Fact]
    public void TheText_CannotCloseTheScriptElement()
    {
        string json = FilmStructuredData.Build(Film, "/film/nebbia", null, [], null);

        Assert.DoesNotContain("</script>", json);
        Assert.DoesNotContain("<b>", json);
    }

    [Theory]
    // Summer time in Rome: +02:00. Winter time: +01:00.
    [InlineData(2026, 9, 22, "2026-09-22T20:30:00+02:00")]
    [InlineData(2026, 12, 9, "2026-12-09T20:30:00+01:00")]
    public void EachShowing_IsAScreeningEvent_WithTheOffsetOfRome(int year, int month, int day, string start)
    {
        CinemaInfo cinema = new("uno", "Cinema Uno", "Perugia", "Via Uno 1");
        FilmCinemaCard card = new(cinema, [new Ticket("20:30", TicketState.Later, "ITA", "3D", "Sala 1")], null);

        using JsonDocument json = JsonDocument.Parse(FilmStructuredData.Build(Film, "/film/nebbia", new DateOnly(year, month, day), [card], null));

        JsonElement screening = json.RootElement.GetProperty("@graph")[1];
        Assert.Equal("ScreeningEvent", screening.GetProperty("@type").GetString());
        Assert.Equal(start, screening.GetProperty("startDate").GetString());
        Assert.Equal("it", screening.GetProperty("inLanguage").GetString());
        Assert.Equal("3D", screening.GetProperty("videoFormat").GetString());
        Assert.Equal("Cinema Uno", screening.GetProperty("location").GetProperty("name").GetString());
        Assert.Equal("Perugia", screening.GetProperty("location").GetProperty("address").GetProperty("addressLocality").GetString());
    }
}
