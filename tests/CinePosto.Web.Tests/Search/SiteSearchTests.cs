using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Search;

namespace CinePosto.Web.Tests.Search;

/// <summary>The search for films and cinemas.</summary>
public sealed class SiteSearchTests
{
    private static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");

    private static readonly FilmInfo[] Films =
    [
        new(1, "nebbia-sul-lago", "Nebbia sul Lago"),
        new(2, "festa", "Festa sintetica", OriginalTitle: "Synthetic Party"),
        new(3, "perche", "Perché no?"),
        new(4, "lago-nero", "Il lago nero"),
    ];

    [Theory]
    [InlineData("Perché NO?", "perche no")]
    [InlineData("  L'amore   è  cieco ", "l amore e cieco")]
    [InlineData("Città di Castello", "citta di castello")]
    [InlineData("3D — 2026", "3d 2026")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Fold_IgnoresCaseAccentsAndPunctuation(string? text, string expected)
    {
        Assert.Equal(expected, SiteSearch.Fold(text));
    }

    [Fact]
    public void AFilm_IsFoundByEveryWord_InAnyOrder_AlsoInTheOriginalTitle()
    {
        Assert.Equal(["Il lago nero", "Nebbia sul Lago"], Titles("lago"));
        Assert.Equal(["Nebbia sul Lago"], Titles("lago nebbia"));
        Assert.Equal(["Perché no?"], Titles("perche"));
        Assert.Equal(["Festa sintetica"], Titles("party"));
        Assert.Empty(Titles("lago party"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("l")]
    [InlineData(" ? ")]
    public void AQueryShorterThanTwoCharacters_FindsNothing(string query)
    {
        Assert.Empty(Titles(query));
    }

    [Fact]
    public void TheResults_StopAtTheLimit()
    {
        Assert.Single(SiteSearch.Films(Films, "lago", Italian, limit: 1));
    }

    [Fact]
    public void ACinema_IsFoundByNameOrCity()
    {
        CinemaInfo[] cinemas = [new("uno", "Cinema Uno", "Perugia"), new("due", "Zenith", "Perugia"), new("tre", "Cinema Tre", "Città di Castello")];

        Assert.Equal(["Cinema Uno", "Zenith"], SiteSearch.Cinemas(cinemas, "perugia", Italian).Select(c => c.Name));
        Assert.Equal(["Cinema Tre"], SiteSearch.Cinemas(cinemas, "citta castello", Italian).Select(c => c.Name));
    }

    [Fact]
    public void AVeryLongQuery_IsCut()
    {
        Assert.Equal(SiteSearch.MaxQueryLength, SiteSearch.Clean(new string('a', 500)).Length);
        Assert.Equal("lago", SiteSearch.Clean("  lago  "));
    }

    [Fact]
    public void ACity_IsFoundOnce_WithItsPageAndItsCinemas()
    {
        static CinemaInfo In(string slug, string city, string citySlug) =>
            new(slug, slug, city, Region: "Umbria", Province: "Perugia", CitySlug: citySlug, RegionSlug: "umbria", ProvinceSlug: "perugia");
        CinemaInfo[] cinemas =
        [
            In("uno", "Perugia", "perugia"),
            In("due", "Perugia", "perugia"),
            In("tre", "Città di Castello", "citta-di-castello"),
            // Without a place of its own there is no page to open.
            new("quattro", "Quattro", "Perugia"),
        ];

        Assert.Equal([new FoundCity("Perugia", "Perugia", "/cinema/umbria/perugia/perugia", 2)], SiteSearch.Cities(cinemas, "peru", Italian));
        Assert.Equal("Città di Castello", Assert.Single(SiteSearch.Cities(cinemas, "CITTA castello", Italian)).Name);
        Assert.Empty(SiteSearch.Cities(cinemas, "uno", Italian));
        Assert.Empty(SiteSearch.Cities(cinemas, "p", Italian));
    }

    private static IEnumerable<string> Titles(string query) => SiteSearch.Films(Films, query, Italian).Select(f => f.Title);
}
