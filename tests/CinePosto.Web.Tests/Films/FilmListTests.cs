using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Films;

namespace CinePosto.Web.Tests.Films;

/// <summary>The rules of the page of the films: which films a day has, the filters and the orders.</summary>
public sealed class FilmListTests
{
    private static readonly DateOnly Day = new(2026, 9, 22);
    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");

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
        Assert.Equal(["Animazione", "Commedia", "Dramma"], list.Genres);
        Assert.False(list.Query.HasFilters);
    }

    [Fact]
    public void AGenre_KeepsItsFilms()
    {
        Assert.Equal(["Alba", "Zeta"], Build(new FilmListQuery(Genre: "Commedia")).Items.Select(i => i.Film.Title));
    }

    [Fact]
    public void TheCinemasOfTheArea_AreTheOnlyOnesCounted_AndOffered()
    {
        CinemaInfo[] terni = [Cinemas[2]];
        FilmList list = FilmList.Build(Films, Showings, terni, Day, new FilmListQuery(), Italian);

        Assert.Equal(["Èco", "Zeta"], list.Items.Select(i => i.Film.Title));
        Assert.Equal([1, 1], list.Items.Select(i => i.CinemaCount));
        Assert.Equal(["tre"], list.CinemaOptions.Select(c => c.Slug));
        Assert.Equal(["Animazione", "Commedia"], list.Genres);

        // A cinema out of the area, such as the one of an address made with another area, is dropped.
        FilmList outside = FilmList.Build(Films, Showings, terni, Day, new FilmListQuery(Cinema: "uno"), Italian);
        Assert.Null(outside.Query.Cinema);
        Assert.Equal(["Èco", "Zeta"], outside.Items.Select(i => i.Film.Title));
    }

    [Fact]
    public void ACinema_KeepsItsFilms()
    {
        Assert.Equal(["Zeta"], Build(new FilmListQuery(Cinema: "uno")).Items.Select(i => i.Film.Title));
    }

    [Fact]
    public void ValuesThatTheDayDoesNotHave_AreDropped()
    {
        FilmList list = Build(new FilmListQuery("Western", "nessuno", "a caso"));

        Assert.Equal(new FilmListQuery(), list.Query);
        Assert.Equal(3, list.Items.Count);
    }

    [Fact]
    public void ByDuration_TheLongestComeFirst_TheUnknownLast()
    {
        FilmList list = Build(new FilmListQuery(Sort: FilmListQuery.ByDuration));

        Assert.Equal(["Alba", "Zeta", "Èco"], list.Items.Select(i => i.Film.Title));
    }

    [Fact]
    public void NothingPassesTheFilters_TheListIsEmpty_AndTheFiltersStay()
    {
        FilmList list = Build(new FilmListQuery(Genre: "Animazione", Cinema: "uno"));

        Assert.Empty(list.Items);
        Assert.Equal(new FilmListQuery(Genre: "Animazione", Cinema: "uno"), list.Query);
    }

    private static FilmList Build(FilmListQuery query) => FilmList.Build(Films, Showings, Cinemas, Day, query, Italian);

    private static ShowingInfo Show(int filmId, string cinema, string day = "2026-09-22", string[]? times = null) =>
        new(filmId, cinema, day, times ?? ["20:00"]);
}
