using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Tests.Home;

// The cases of web/tests/home.test.mjs, where these rules lived before the home was drawn on the server, with the same
// data; then the changes of the redesign (two cinemas in the hero, distances).
public sealed class HomeModelTests
{
    private static readonly DateOnly Today = new(2026, 11, 28);
    private static readonly DateOnly Tomorrow = new(2026, 11, 29);

    // 14:37 in Rome, as in the mockup.
    private static readonly RomeNow Now = new(Today, (14 * 60) + 37);

    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");

    private static readonly CinemaInfo Uno = new("uno", "Cinema Uno", "Perugia");
    private static readonly CinemaInfo Due = new("due", "Cinema Due", "Terni");
    private static readonly CinemaInfo Tre = new("tre", "Cinema Tre", "Foligno");
    private static readonly IReadOnlyList<CinemaInfo> Cinemas = [Uno, Due, Tre];

    private static readonly IReadOnlyList<FilmInfo> Films = [Film(1, "Alba"), Film(2, "Brezza"), Film(3, "Cielo"), Film(4, "Duna")];

    private static readonly IReadOnlyList<ShowingInfo> Showings =
    [
        Show(1, "uno", Today, ["14:10", "15:20", "19:00", "21:30"]),
        Show(1, "due", Today, ["15:20", "17:00"]),
        Show(2, "uno", Today, ["16:00"], language: "VO"),
        Show(3, "due", Today, ["09:00", "11:00"]),
        Show(4, "uno", Tomorrow, ["15:10"]),
        Show(4, "due", Tomorrow, ["18:00"]),
        Show(1, "tre", Tomorrow, ["20:00"]),
    ];

    private static readonly IReadOnlyList<CalendarInfo> Calendar =
    [
        new("2026-11-28", ["due", "uno"]),
        new("2026-11-29", ["due", "tre", "uno"]),
    ];

    [Fact]
    public void AStartTime_IsPastOnlyTodayAndOnlyOnceItHasGoneBy()
    {
        Assert.Equal(TicketState.Past, HomeModel.StateOf("14:10", Today, Now));
        Assert.Equal(TicketState.Later, HomeModel.StateOf("14:37", Today, Now));
        Assert.Equal(TicketState.Later, HomeModel.StateOf("00:10", Tomorrow, Now));
        Assert.Equal(TicketState.Later, HomeModel.StateOf("00:10", new DateOnly(2026, 9, 22), Now));
    }

    [Fact]
    public void OnlyTodayHasANextShowing_TheFirstOneThatHasNotStarted()
    {
        Ticket[] tickets = [new("14:10", TicketState.Past), new("15:20", TicketState.Later), new("17:00", TicketState.Later)];

        Assert.Equal([TicketState.Past, TicketState.Next, TicketState.Later], HomeModel.MarkNext(tickets, Today, Now).Select(t => t.State));
        Assert.Equal([TicketState.Past, TicketState.Later, TicketState.Later], HomeModel.MarkNext(tickets, Tomorrow, Now).Select(t => t.State));
    }

    [Fact]
    public void AGridCard_ShowsTheNextThreeStartTimesOnceEach_AndCountsTheOthers()
    {
        GridCard alba = Cards(Today).Single(c => c.Film.Id == 1);

        Assert.Equal(["15:20 Next", "17:00 Later", "19:00 Later"], alba.Tickets.Select(t => $"{t.Time} {t.State}"));
        Assert.Equal(1, alba.More);
        Assert.Equal(2, alba.CinemaCount);
        Assert.False(alba.Finished);
        Assert.False(alba.AllOriginal);
    }

    [Fact]
    public void FilmsWithNothingLeftTodayGoLast_AndAFilmAllInTheOriginalLanguageIsFlagged()
    {
        IReadOnlyList<GridCard> cards = Cards(Today);

        Assert.Equal(["Alba", "Brezza", "Cielo"], cards.Select(c => c.Film.Title));
        Assert.True(cards[2].Finished);
        Assert.Empty(cards[2].Tickets);
        Assert.True(cards[1].AllOriginal);
    }

    [Fact]
    public void OnAnotherDay_NoStartTimeIsPastOrNext()
    {
        Assert.All(Cards(Tomorrow).SelectMany(c => c.Tickets), t => Assert.Equal(TicketState.Later, t.State));
    }

    [Fact]
    public void TheCityFilter_KeepsOnlyTheShowingsOfItsCinemas()
    {
        IReadOnlyList<ProgrammeEntry> programme = HomeModel.DayProgramme(Showings, Films, Cinemas, Today, "Terni");

        Assert.Equal(["Alba", "Cielo"], programme.Select(e => e.Film.Title).Order());
        Assert.Single(programme.Single(e => e.Film.Id == 1).Rows);
    }

    [Fact]
    public void CinemaBlocks_NeverMarkANextTicket_AndListTheTimesThatStarted()
    {
        IReadOnlyList<CinemaBlock> blocks = Blocks(Cinemas);

        Assert.Equal(["due", "uno", "tre"], blocks.Select(b => b.Cinema.Slug));
        Assert.All(blocks.SelectMany(b => b.Films.SelectMany(f => f.Times.Valid)), t => Assert.Equal(TicketState.Later, t.State));
        // Alba in Cinema Uno: 14:10 has started, 15:20, 19:00 and 21:30 are tickets.
        TimeSplit alba = blocks.Single(b => b.Cinema.Slug == "uno").Films.Single(f => f.Film.Id == 1).Times;
        Assert.Equal(["14:10"], alba.Started);
        Assert.Equal(["15:20", "19:00", "21:30"], alba.Valid.Select(t => t.Time));
    }

    [Fact]
    public void SplitTimes_Today_ListsTheStartedTimesApart_AndShowsTheOthers()
    {
        TimeSplit split = HomeModel.SplitTimes(Times("14:10", "14:15", "14:37", "18:00"), Today, Now);

        Assert.Equal(["14:10", "14:15"], split.Started);
        Assert.Equal(["14:37", "18:00"], split.Valid.Select(t => t.Time));
        Assert.Equal((2, 0), (split.VisibleCount, split.More));
    }

    [Fact]
    public void SplitTimes_TodayWithNothingStarted_ShowsEveryTime()
    {
        TimeSplit split = HomeModel.SplitTimes(Times("15:00", "18:00", "21:00"), Today, Now);

        Assert.Empty(split.Started);
        Assert.Equal((3, 3, 0), (split.Valid.Count, split.VisibleCount, split.More));
    }

    [Fact]
    public void CinemaBlocks_PutTheFilmThatStartsFirstOnTop_AndThoseWithNothingLeftLast()
    {
        // In Cinema Uno at 14:37: Brezza at 16:00, Alba from 15:20; at 12:00 Alba starts first (14:10).
        IReadOnlyList<ProgrammeEntry> programme = HomeModel.DayProgramme(Showings, Films, [Uno], Today);

        Assert.Equal(["Alba", "Brezza"], HomeModel.CinemaBlocks([Uno], programme, Calendar, Today, Now, Italian)[0].Films.Select(f => f.Film.Title));

        IReadOnlyList<ShowingInfo> later = [Show(1, "uno", Today, ["14:10"]), Show(2, "uno", Today, ["16:00"]), Show(3, "uno", Today, ["15:00"])];
        IReadOnlyList<ProgrammeEntry> evening = HomeModel.DayProgramme(later, Films, [Uno], Today);
        // Alba has started: it comes after the others, which go by their next time.
        Assert.Equal(["Cielo", "Brezza", "Alba"], HomeModel.CinemaBlocks([Uno], evening, Calendar, Today, Now, Italian)[0].Films.Select(f => f.Film.Title));
    }

    [Fact]
    public void WithNight_MovesTheStartsAfterMidnightToTheEndOfTheEveningBefore()
    {
        // Showings of the 29th: Duna at 00:30 (the night after the 28th) and 15:10; Cielo only at 01:00.
        IReadOnlyList<ShowingInfo> next = [Show(4, "uno", Tomorrow, ["00:30", "15:10"]), Show(3, "uno", Tomorrow, ["01:00"])];
        IReadOnlyList<ShowingInfo> day = [Show(4, "uno", Today, ["02:00", "22:00"])];
        RomeNow morning = new(Today, 9 * 60);

        IReadOnlyList<ProgrammeEntry> programme = HomeModel.WithNight(
            HomeModel.DayProgramme(day, Films, [Uno], Today), HomeModel.DayProgramme(next, Films, [Uno], Tomorrow), Today, morning);

        // 02:00 of the 28th belongs to the night of the 27th; 15:10 of the 29th stays on the 29th.
        IReadOnlyList<Ticket> duna = programme.Single(e => e.Film.Id == 4).Rows.Single().Times;
        Assert.Equal([("22:00", false), ("00:30", true)], duna.Select(t => (t.Time, t.NextDay)));
        Assert.Equal([("01:00", true)], programme.Single(e => e.Film.Id == 3).Rows.Single().Times.Select(t => (t.Time, t.NextDay)));

        // In the row the night comes after the evening, and counts for the order of the films after it.
        CinemaBlock block = HomeModel.CinemaBlocks([Uno], programme, Calendar, Today, morning, Italian)[0];
        Assert.Equal(["Duna", "Cielo"], block.Films.Select(f => f.Film.Title));
        Assert.Equal(["22:00", "00:30"], block.Films[0].Times.Valid.Select(t => t.Time));
    }

    [Fact]
    public void WithNight_Today_KeepsAStartOfTheNightThatHasNotStartedYet()
    {
        IReadOnlyList<ShowingInfo> day = [Show(4, "uno", Today, ["00:30", "02:00", "22:00"])];
        RomeNow oneAm = new(Today, 60);

        IReadOnlyList<ProgrammeEntry> programme = HomeModel.WithNight(HomeModel.DayProgramme(day, Films, [Uno], Today), [], Today, oneAm);

        Assert.Equal(["02:00", "22:00"], programme.Single().Rows.Single().Times.Select(t => t.Time));
        // Once it has gone by it leaves: at 14:37 only the evening is left.
        Assert.Equal(["22:00"], HomeModel.WithNight(HomeModel.DayProgramme(day, Films, [Uno], Today), [], Today, Now).Single().Rows.Single().Times.Select(t => t.Time));
    }

    [Fact]
    public void SplitTimes_AStartAfterMidnight_HasStartedOnlyOnTheDayAfter()
    {
        Ticket[] times = [new("00:30", TicketState.Later, NextDay: true), new("15:00", TicketState.Later)];

        Assert.Equal(["15:00", "00:30"], HomeModel.SplitTimes(times, Today, Now).Valid.Select(t => t.Time));
        TimeSplit afterMidnight = HomeModel.SplitTimes(times, Today, new RomeNow(Tomorrow, 60));
        Assert.Equal(["00:30"], afterMidnight.Started);
    }

    [Fact]
    public void SplitTimes_OnAnotherDay_HasNoStartedLine_AndShowsEveryTime()
    {
        TimeSplit split = HomeModel.SplitTimes(Times("09:00", "10:00", "11:00"), Tomorrow, Now);

        Assert.Empty(split.Started);
        Assert.Equal(3, split.VisibleCount);
    }

    [Theory]
    // Exactly six: all of them. Seven: five and "+2". More: five and the rest.
    [InlineData(6, 6, 0)]
    [InlineData(7, 5, 2)]
    [InlineData(10, 5, 5)]
    [InlineData(1, 1, 0)]
    [InlineData(0, 0, 0)]
    public void SplitTimes_ShowsAtMostSixPlaces(int count, int visible, int more)
    {
        // Every half hour from 15:00, all still to come at 14:37.
        Ticket[] times = [.. Enumerable.Range(0, count).Select(i => new Ticket(new TimeOnly(15, 0).AddMinutes(30 * i).ToString("HH:mm", CultureInfo.InvariantCulture), TicketState.Later))];

        TimeSplit split = HomeModel.SplitTimes(times, Today, Now);

        Assert.Equal((visible, more), (split.VisibleCount, split.More));
        Assert.Equal(count, split.Valid.Count);
    }

    [Fact]
    public void SplitTimes_TheTimesThatStartedDoNotCountForTheLimit()
    {
        // Three started and six to come: the six are all shown.
        TimeSplit split = HomeModel.SplitTimes(Times("10:00", "11:00", "12:00", "15:00", "16:00", "17:00", "18:00", "19:00", "20:00"), Today, Now);

        Assert.Equal(3, split.Started.Count);
        Assert.Equal((6, 0), (split.VisibleCount, split.More));
    }

    [Fact]
    public void SplitTimes_ComparesWithTheTimeInRome_NotUtc()
    {
        // 25 October 2026: at 01:00 UTC the clocks of Rome went back from 03:00 to 02:00, so at 01:30 UTC it is 02:30 in
        // Rome. Compared with UTC the show at 02:00 would still be ahead; in Rome it has started.
        RomeNow afterChange = RomeClock.Now(new FixedClock(new DateTimeOffset(2026, 10, 25, 1, 30, 0, TimeSpan.Zero)));
        DateOnly day = new(2026, 10, 25);

        Assert.Equal(new RomeNow(day, (2 * 60) + 30), afterChange);
        TimeSplit split = HomeModel.SplitTimes(Times("02:00", "02:45"), day, afterChange);
        Assert.Equal(["02:00"], split.Started);
        Assert.Equal(["02:45"], split.Valid.Select(t => t.Time));

        // 23:30 UTC on 24 October is already the 25th in Rome (01:30, summer time): the 24th has nothing started.
        RomeNow lateUtc = RomeClock.Now(new FixedClock(new DateTimeOffset(2026, 10, 24, 23, 30, 0, TimeSpan.Zero)));
        Assert.Equal(day, lateUtc.Date);
        Assert.Empty(HomeModel.SplitTimes(Times("23:00"), new DateOnly(2026, 10, 24), lateUtc).Started);
    }

    [Fact]
    public void ACinemaWithNothingOnTheDay_ComesLastAndPointsToItsNextDay()
    {
        CinemaBlock tre = Blocks(Cinemas)[^1];

        Assert.Empty(tre.Films);
        Assert.Equal(Tomorrow, tre.NextDate);
    }

    [Fact]
    public void WithDistances_TheNearestCinemaComesFirst_StillAfterThoseWithShowings()
    {
        CinemaInfo[] measured = [Uno with { DistanceKm = 30 }, Due with { DistanceKm = 5 }, Tre with { DistanceKm = 1 }];

        Assert.Equal(["due", "uno", "tre"], Blocks(measured).Select(b => b.Cinema.Slug));

        CinemaInfo[] reversed = [Uno with { DistanceKm = 2 }, Due with { DistanceKm = 9 }, Tre with { DistanceKm = 1 }];
        Assert.Equal(["uno", "due", "tre"], Blocks(reversed).Select(b => b.Cinema.Slug));
    }

    [Fact]
    public void TwoShowingsWithTheSameTime_BecomeOneTicket_ThatKeepsOnlyWhatTheyShare()
    {
        ShowingInfo[] twice =
        [
            Show(1, "uno", Today, ["18:00"], language: "VO", format: "3D", room: "Sala 1"),
            Show(1, "uno", Today, ["18:00"], language: "ITA", format: "3D", room: "Sala 2"),
        ];

        ProgrammeEntry entry = Assert.Single(HomeModel.DayProgramme(twice, Films, Cinemas, Today));

        Assert.Equal(new Ticket("18:00", TicketState.Later, null, "3D", null), Assert.Single(entry.Rows[0].Times));
    }

    [Fact]
    public void AShowingWithoutStartTimes_DoesNotPutItsFilmOnTheDay()
    {
        Assert.Empty(HomeModel.DayProgramme([Show(1, "uno", Today, [])], Films, Cinemas, Today));
    }

    [Fact]
    public void FeaturedFilms_MostScreeningsStillToStart_ThenMostCinemas_ThenTitle()
    {
        // Alba has 5 screenings left (3 in uno, 2 in due), Brezza 1, Cielo none.
        Assert.Equal(["Alba", "Brezza"], Featured(Today, Now).Select(e => e.Film.Title));
        // Tomorrow Duna has two screenings in two cinemas and Alba one.
        Assert.Equal(["Duna", "Alba"], Featured(Tomorrow, Now).Select(e => e.Film.Title));
    }

    [Fact]
    public void LateInTheDay_AllTheScreeningsOfTheDayAreCounted()
    {
        RomeNow night = new(Today, (23 * 60) + 30);

        Assert.Equal(["Alba", "Cielo", "Brezza"], Featured(Today, night).Select(e => e.Film.Title));
    }

    [Fact]
    public void FeaturedFilms_StopAtFive()
    {
        List<FilmInfo> films = [.. Enumerable.Range(1, 8).Select(i => Film(i, $"Film {i}"))];
        List<ShowingInfo> showings = [.. films.Select(f => Show(f.Id, "uno", Tomorrow, ["20:00"]))];

        IReadOnlyList<ProgrammeEntry> programme = HomeModel.DayProgramme(showings, films, Cinemas, Tomorrow);

        Assert.Equal(HomeModel.FeaturedLimit, HomeModel.FeaturedFilms(programme, Tomorrow, Now, Italian).Count);
    }

    [Fact]
    public void TheHero_PutsTheCinemaThatStartsFirstOnTop_AndMarksOneNextTicket()
    {
        HeroSlide hero = HomeModel.Hero(Featured(Today, Now)[0], Today, Now, Italian);

        // Both cinemas start at 15:20: the name decides.
        Assert.Equal(["due", "uno"], hero.Rows.Select(r => r.Cinema.Slug));
        Assert.Equal([TicketState.Next, TicketState.Later], hero.Rows[0].Times.Select(t => t.State));
        Assert.Equal([TicketState.Later, TicketState.Later, TicketState.Later], hero.Rows[1].Times.Select(t => t.State));
        Assert.Equal(new HeroLead(HeroLeadKind.Countdown, "15:20", 43, "Cinema Due"), hero.Lead);
        Assert.Equal(2, hero.CinemaCount);
        Assert.Equal(0, hero.MoreCinemas);
    }

    [Fact]
    public void TheHero_ShowsAtMostTwoCinemas_AndCountsTheOthers()
    {
        ShowingInfo[] four = [.. new[] { "uno", "due", "tre", "quattro" }.Select((slug, i) => Show(1, slug, Today, [$"1{6 + i}:00"]))];
        CinemaInfo[] cinemas = [Uno, Due, Tre, new("quattro", "Cinema Quattro", "Spoleto")];

        HeroSlide hero = HomeModel.Hero(Assert.Single(HomeModel.DayProgramme(four, Films, cinemas, Today)), Today, Now, Italian);

        Assert.Equal(["uno", "due"], hero.Rows.Select(r => r.Cinema.Slug));
        Assert.Equal(2, hero.MoreCinemas);
        Assert.Equal(4, hero.CinemaCount);
    }

    [Fact]
    public void WithDistances_TheHeroShowsTheNearestCinemas()
    {
        ShowingInfo[] four = [.. new[] { "uno", "due", "tre" }.Select((slug, i) => Show(1, slug, Today, [$"1{6 + i}:00"]))];
        CinemaInfo[] cinemas = [Uno with { DistanceKm = 40 }, Due with { DistanceKm = 12 }, Tre with { DistanceKm = 3 }];

        HeroSlide hero = HomeModel.Hero(Assert.Single(HomeModel.DayProgramme(four, Films, cinemas, Today)), Today, Now, Italian);

        Assert.Equal(["tre", "due"], hero.Rows.Select(r => r.Cinema.Slug));
        // The next ticket and the sentence are those of the nearest cinema.
        Assert.Equal(TicketState.Next, hero.Rows[0].Times[0].State);
        // 18:00 is 203 minutes away: the sentence names the time.
        Assert.Equal(new HeroLead(HeroLeadKind.NextAt, "18:00", Cinema: "Cinema Tre"), hero.Lead);
        Assert.Equal(1, hero.MoreCinemas);
    }

    [Fact]
    public void TheHero_NamesTheTimeWhenTheNextShowingIsMoreThanTwoHoursAway()
    {
        RomeNow morning = new(Today, 8 * 60);
        ProgrammeEntry brezza = HomeModel.DayProgramme(Showings, Films, Cinemas, Today).Single(e => e.Film.Id == 2);

        Assert.Equal(new HeroLead(HeroLeadKind.NextAt, "16:00", Cinema: "Cinema Uno"), HomeModel.Hero(brezza, Today, morning, Italian).Lead);
    }

    [Fact]
    public void TheHeroOfAnotherDay_NamesTheFirstShowing_AndHasNoNextTicket()
    {
        HeroSlide hero = HomeModel.Hero(Featured(Tomorrow, Now)[0], Tomorrow, Now, Italian);

        Assert.Equal(new HeroLead(HeroLeadKind.FirstAt, "15:10", Cinema: "Cinema Uno"), hero.Lead);
        Assert.All(hero.Rows.SelectMany(r => r.Times), t => Assert.Equal(TicketState.Later, t.State));
    }

    [Fact]
    public void TheHeroOfAFilmThatIsOver_ShowsItsTimesAsStarted()
    {
        ProgrammeEntry cielo = HomeModel.DayProgramme(Showings, Films, Cinemas, Today).Single(e => e.Film.Id == 3);

        HeroSlide hero = HomeModel.Hero(cielo, Today, Now, Italian);

        Assert.Equal(new HeroLead(HeroLeadKind.None), hero.Lead);
        Assert.Equal([TicketState.Past, TicketState.Past], hero.Rows[0].Times.Select(t => t.State));
    }

    [Theory]
    [InlineData("https://cinema.example/biglietti", true)]
    [InlineData("http://cinema.example/", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("/relativo", false)]
    [InlineData("ftp://cinema.example/", false)]
    [InlineData(null, false)]
    public void OnlyWebAddresses_AreUsedAsLinks(string? url, bool kept)
    {
        Assert.Equal(kept ? url : null, HomeModel.WebUrl(url));
    }

    [Fact]
    public void ATicket_KeepsTheTicketPageOfItsShowing_TheFirstOneWhenTwoShowingsHaveTheTime()
    {
        ShowingInfo[] showings =
        [
            Show(1, "uno", Today, ["15:00", "18:00"]) with { SourceUrl = "https://uno.example/a" },
            Show(1, "uno", Today, ["18:00", "21:00"]) with { SourceUrl = "https://uno.example/b" },
            Show(1, "uno", Today, ["22:00"]) with { SourceUrl = "javascript:alert(1)" },
        ];

        ProgrammeRow row = HomeModel.DayProgramme(showings, Films, Cinemas, Today).Single().Rows.Single();

        Assert.Equal(
            [("15:00", "https://uno.example/a"), ("18:00", "https://uno.example/a"), ("21:00", "https://uno.example/b"), ("22:00", null)],
            row.Times.Select(t => (t.Time, t.Url)));
    }

    [Theory]
    [InlineData("17:59", TimeBand.Afternoon, true)]
    [InlineData("18:00", TimeBand.Afternoon, false)]
    [InlineData("18:00", TimeBand.Evening, true)]
    [InlineData("10:30", TimeBand.Evening, false)]
    [InlineData("10:30", TimeBand.All, true)]
    public void AStartTime_IsInTheAfternoonBefore18_AndInTheEveningFrom18(string time, TimeBand band, bool expected)
    {
        Assert.Equal(expected, HomeModel.InBand(new Ticket(time, TicketState.Later), band));
    }

    [Fact]
    public void TheFilters_KeepOnlyTheTimesThatPass_AndDropWhatIsLeftEmpty()
    {
        IReadOnlyList<ProgrammeEntry> programme = HomeModel.DayProgramme(Showings, Films, Cinemas, Today);

        IReadOnlyList<ProgrammeEntry> evening = HomeModel.Filtered(programme, new HomeQuery { Band = TimeBand.Evening });
        ProgrammeEntry alba = Assert.Single(evening);
        ProgrammeRow row = Assert.Single(alba.Rows);
        Assert.Equal("uno", row.Cinema.Slug);
        Assert.Equal(["19:00", "21:30"], row.Times.Select(t => t.Time));

        ProgrammeEntry original = Assert.Single(HomeModel.Filtered(programme, new HomeQuery { OriginalOnly = true }));
        Assert.Equal("Brezza", original.Film.Title);
        Assert.True(original.AllOriginal);

        // Both have to hold: nothing is in the original language in the evening.
        Assert.Empty(HomeModel.Filtered(programme, new HomeQuery { Band = TimeBand.Evening, OriginalOnly = true }));
        Assert.Equal(programme.Select(e => e.Film), HomeModel.Filtered(programme, new HomeQuery()).Select(e => e.Film));
    }

    [Fact]
    public void AGenre_KeepsTheFilmsThatHaveOneOfThoseChosen()
    {
        FilmInfo[] films = [.. Films.Select(f => f with { Genres = f.Title == "Brezza" ? ["azione / Commedia"] : ["Horror"] })];
        IReadOnlyList<ProgrammeEntry> programme = HomeModel.DayProgramme(Showings, films, Cinemas, Today);

        Assert.Equal(["Brezza"], HomeModel.Filtered(programme, new HomeQuery { Genres = ["Azione"] }).Select(e => e.Film.Title));
        Assert.Equal(programme.Count, HomeModel.Filtered(programme, new HomeQuery { Genres = ["Commedia", "Horror"] }).Count);
    }

    [Fact]
    public void Soon_IsToday_Within2HoursAnd15Km_OneCardPerFilm_TheSoonestFirst()
    {
        // Uno is 2 km away, Due 14 km, Tre 16 km. It is 14:37.
        CinemaInfo uno = Uno with { DistanceKm = 2 }, due = Due with { DistanceKm = 14 }, tre = Tre with { DistanceKm = 16 };
        ShowingInfo[] showings =
        [
            Show(1, "uno", Today, ["14:30", "15:20", "16:37"]),
            Show(1, "due", Today, ["15:00"]),
            Show(2, "tre", Today, ["14:40"]),
            Show(3, "uno", Today, ["16:38"]),
            Show(4, "due", Today, ["14:37"]),
        ];
        IReadOnlyList<ProgrammeEntry> programme = HomeModel.DayProgramme(showings, Films, [uno, due, tre], Today);

        IReadOnlyList<SoonCard> soon = HomeModel.Soon(programme, Today, Now, Italian);

        // Duna starts now; Alba soonest at Due (15:00, 23 minutes); Brezza is too far; Cielo is 121 minutes away.
        Assert.Equal([("Duna", "due", "14:37", 0), ("Alba", "due", "15:00", 23)], soon.Select(c => (c.Film.Title, c.Cinema.Slug, c.Ticket.Time, c.Minutes)));
        Assert.All(soon, c => Assert.Equal(TicketState.Next, c.Ticket.State));
        Assert.Empty(HomeModel.Soon(HomeModel.DayProgramme(showings, Films, [uno, due, tre], Tomorrow), Tomorrow, Now, Italian));
    }

    [Fact]
    public void Soon_HasAtMostThreeCards()
    {
        CinemaInfo uno = Uno with { DistanceKm = 1 };
        ShowingInfo[] showings = [.. Films.Select(f => Show(f.Id, "uno", Today, ["15:00"]))];

        Assert.Equal(HomeModel.SoonLimit, HomeModel.Soon(HomeModel.DayProgramme(showings, Films, [uno], Today), Today, Now, Italian).Count);
    }

    [Fact]
    public void Nearby_PutsTheFollowedFirst_ThenTheNearest_WithWhatTheyHaveToday()
    {
        CinemaInfo[] measured = [Uno with { DistanceKm = 3 }, Due with { DistanceKm = 50 }, Tre with { DistanceKm = 1 }];
        IReadOnlyList<ProgrammeEntry> programme = HomeModel.DayProgramme(Showings, Films, measured, Today);

        IReadOnlyList<NearbyCinema> nearby = HomeModel.Nearby(measured, programme, new HashSet<string> { "due" }, Today, Now, Italian);

        Assert.Equal(["due", "tre", "uno"], nearby.Select(n => n.Cinema.Slug));
        Assert.True(nearby[0].Followed);
        // Due: Alba (15:20, 17:00) and Cielo (all started); Tre: nothing today; Uno: Alba and Brezza, next 15:20.
        Assert.Equal((2, "15:20"), (nearby[0].FilmCount, nearby[0].NextTime));
        Assert.Equal((0, (string?)null), (nearby[1].FilmCount, nearby[1].NextTime));
        Assert.Equal((2, "15:20"), (nearby[2].FilmCount, nearby[2].NextTime));
    }

    [Fact]
    public void Nearby_WithoutDistances_HasOnlyTheFollowed_AndAtMostSix()
    {
        Assert.Equal(["tre"], HomeModel.Nearby(Cinemas, [], new HashSet<string> { "tre" }, Today, Now, Italian).Select(n => n.Cinema.Slug));

        CinemaInfo[] many = [.. Enumerable.Range(1, 9).Select(i => new CinemaInfo($"c{i}", $"Cinema {i}", "Perugia", DistanceKm: i))];
        Assert.Equal(HomeModel.NearbyLimit, HomeModel.Nearby(many, [], new HashSet<string>(), Today, Now, Italian).Count);
    }

    private static IReadOnlyList<GridCard> Cards(DateOnly date) =>
        HomeModel.GridCards(HomeModel.DayProgramme(Showings, Films, Cinemas, date), date, Now, Italian);

    private static IReadOnlyList<CinemaBlock> Blocks(IReadOnlyList<CinemaInfo> cinemas) =>
        HomeModel.CinemaBlocks(cinemas, HomeModel.DayProgramme(Showings, Films, cinemas, Today), Calendar, Today, Now, Italian);

    private static IReadOnlyList<ProgrammeEntry> Featured(DateOnly date, RomeNow now) =>
        HomeModel.FeaturedFilms(HomeModel.DayProgramme(Showings, Films, Cinemas, date), date, now, Italian);

    private static Ticket[] Times(params string[] times) => [.. times.Select(t => new Ticket(t, TicketState.Later))];

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static FilmInfo Film(int id, string title) => new(id, $"film-{id}", title, DurationMinutes: 100);

    private static ShowingInfo Show(int filmId, string cinema, DateOnly date, string[] times, string? language = "ITA", string? format = null, string? room = null) =>
        new(filmId, cinema, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), times, language, format, room);
}
