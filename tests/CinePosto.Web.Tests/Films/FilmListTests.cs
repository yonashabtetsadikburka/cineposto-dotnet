using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Films;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Tests.Films;

/// <summary>The rules of the page of the films: which films a day has, the filters and the orders.</summary>
public sealed class FilmListTests
{
    private static readonly DateOnly Day = new(2026, 9, 22);
    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");
    private static readonly RomeNow Now = new(Day, (14 * 60) + 37);

    private static readonly CinemaInfo[] Cinemas =
    [
        new("uno", "Cinema Uno", "Perugia"),
        new("due", "Cinema Due", "Perugia"),
        new("tre", "Cinema Tre", "Terni"),
    ];

    private static readonly FilmInfo[] Films =
    [
        new(1, "zeta", "Zeta", DurationMinutes: 90, Genres: ["Commedia"]),
        new(2, "alba", "Alba", DurationMinutes: 140, Genres: ["Dramma", "Commedia"]),
        new(3, "ecco", "Èco", Genres: ["Animazione"]),
        new(4, "domani", "Domani", Genres: ["Dramma"]),
    ];

    private static readonly ShowingInfo[] Showings =
    [
        Show(1, "uno"), Show(1, "tre"),
        Show(2, "due"),
        Show(3, "tre"),
        Show(4, "uno", day: "2026-09-23"),
        Show(4, "due", times: []),
    ];

    [Fact]
    public void TheDay_HasTheFilmsWithStartTimes_ByTitle_WithTheirCinemas()
    {
        FilmList list = Build(new FilmListQuery());

        // "Èco" is ordered as an E, as Italian does; a film without start times that day is not there.
        Assert.Equal(["Alba", "Èco", "Zeta"], list.Items.Select(i => i.Film.Title));
        Assert.Equal([1, 1, 2], list.Items.Select(i => i.CinemaCount));
        Assert.Equal(["Animazione", "Commedia", "Drammatico"], list.Genres);
        Assert.False(list.Query.HasFilters);
    }

    [Fact]
    public void AGenre_KeepsItsFilms_AndMoreGenresAddTheirs()
    {
        Assert.Equal(["Alba", "Zeta"], Titles(new FilmListQuery { Genres = ["Commedia"] }));
        Assert.Equal(["Alba", "Èco"], Titles(new FilmListQuery { Genres = ["Animazione", "Drammatico"] }));
    }

    [Fact]
    public void TheGenres_AreSplit_AndWrittenInOneWay()
    {
        static FilmInfo Film(params string[] genres) => new(1, "a", "A", Genres: genres);

        Assert.Equal(["Animazione", "Famiglia"], FilmGenres.Of(Film("animazione / Famiglia", "Animazione")));
        Assert.Equal(["Thriller", "Giallo", "Drammatico", "Storico"], FilmGenres.Of(Film("thriller - Giallo", "Dramma, Storia")));
        // A hyphen inside a word is not a separator.
        Assert.Equal(["Sci-fi"], FilmGenres.Of(Film("sci-fi", " ")));
        Assert.Empty(FilmGenres.Of(new FilmInfo(1, "a", "A")));
        Assert.True(FilmGenres.Matches(Film("COMMEDIA"), ["Commedia"]));
        Assert.False(FilmGenres.Matches(Film(), ["Commedia"]));
    }

    [Fact]
    public void TheCinemasOfTheArea_AreTheOnlyOnesCounted_AndOffered()
    {
        CinemaInfo[] terni = [Cinemas[2]];
        FilmList list = FilmList.Build(Films, Showings, terni, Day, new FilmListQuery(), Now, Italian);

        Assert.Equal(["Èco", "Zeta"], list.Items.Select(i => i.Film.Title));
        Assert.Equal([1, 1], list.Items.Select(i => i.CinemaCount));
        Assert.Equal(["tre"], list.CinemaOptions.Select(c => c.Slug));
        Assert.Equal(["Animazione", "Commedia"], list.Genres);

        // A cinema out of the area, such as the one of an address made with another area, is dropped.
        FilmList outside = FilmList.Build(Films, Showings, terni, Day, new FilmListQuery { Cinemas = ["uno"] }, Now, Italian);
        Assert.Empty(outside.Query.Cinemas);
        Assert.Equal(["Èco", "Zeta"], outside.Items.Select(i => i.Film.Title));
    }

    [Fact]
    public void ACinema_KeepsItsFilms_AndMoreCinemasAddTheirs()
    {
        Assert.Equal(["Zeta"], Titles(new FilmListQuery { Cinemas = ["uno"] }));
        Assert.Equal(["Alba", "Zeta"], Titles(new FilmListQuery { Cinemas = ["uno", "due"] }));
        // A genre and a cinema have to hold both.
        Assert.Equal(["Alba"], Titles(new FilmListQuery { Cinemas = ["uno", "due"], Genres = ["Drammatico"] }));
    }

    [Fact]
    public void TheCinemas_AreOfferedFromTheNearest()
    {
        CinemaInfo[] cinemas = [Cinemas[0] with { DistanceKm = 9 }, Cinemas[1] with { DistanceKm = 20 }, Cinemas[2] with { DistanceKm = 1.2 }];
        FilmList list = FilmList.Build(Films, Showings, cinemas, Day, new FilmListQuery(), Now, Italian);

        Assert.Equal(["tre", "uno", "due"], list.CinemaOptions.Select(c => c.Slug));
        Assert.Equal(["due", "tre", "uno"], Build(new FilmListQuery()).CinemaOptions.Select(c => c.Slug));
    }

    [Fact]
    public void ValuesThatTheDayDoesNotHave_AreDropped()
    {
        FilmList list = Build(new FilmListQuery { Genres = ["Western", ""], Cinemas = ["nessuno"], Sort = "a caso" });

        Assert.False(list.Query.HasFilters);
        Assert.Equal(FilmListQuery.ByTitle, list.Query.Sort);
        Assert.Equal(3, list.Items.Count);
    }

    [Fact]
    public void ByDuration_TheShortestComeFirst_TheUnknownLast()
    {
        Assert.Equal(["Zeta", "Alba", "Èco"], Titles(new FilmListQuery { Sort = FilmListQuery.ByDuration }));
    }

    [Fact]
    public void ByTime_TheFilmThatStartsFirstComesFirst_AndWhatHasAllStartedLast()
    {
        // It is 14:37: "Alba" has started, "Zeta" starts at 21:00 at Uno and at 15:00 at Tre, "Èco" at 18:00.
        ShowingInfo[] showings = [Show(2, "due", times: ["10:00"]), Show(1, "uno", times: ["14:00", "21:00"]), Show(1, "tre", times: ["15:00"]), Show(3, "tre", times: ["18:00"])];
        FilmListItem[] At(RomeNow now, params string[] cinemas) =>
            [.. FilmList.Build(Films, showings, Cinemas, Day, new FilmListQuery { Cinemas = cinemas, Sort = FilmListQuery.ByTime }, now, Italian).Items];

        Assert.Equal([("Zeta", "15:00"), ("Èco", "18:00"), ("Alba", null)], At(Now).Select(i => (i.Film.Title, i.NextTime)));
        // Only the cinemas chosen count; the number of cinemas of a film does not change.
        Assert.Equal([("Zeta", "21:00", 2), ("Alba", null, 1)], At(Now, "uno", "due").Select(i => (i.Film.Title, i.NextTime, i.CinemaCount)));
        // Seen from the day before, nothing has started.
        Assert.Equal(["Alba", "Zeta", "Èco"], At(Now with { Date = Day.AddDays(-1) }).Select(i => i.Film.Title));
    }

    [Fact]
    public void NothingPassesTheFilters_TheListIsEmpty_AndTheFiltersStay()
    {
        FilmList list = Build(new FilmListQuery { Genres = ["Animazione"], Cinemas = ["uno"] });

        Assert.Empty(list.Items);
        Assert.Equal(["Animazione"], list.Query.Genres);
        Assert.Equal(["uno"], list.Query.Cinemas);
    }

    private static FilmList Build(FilmListQuery query) => FilmList.Build(Films, Showings, Cinemas, Day, query, Now, Italian);

    private static IEnumerable<string> Titles(FilmListQuery query) => Build(query).Items.Select(i => i.Film.Title);

    private static ShowingInfo Show(int filmId, string cinema, string day = "2026-09-22", string[]? times = null) =>
        new(filmId, cinema, day, times ?? ["20:00"]);
}
