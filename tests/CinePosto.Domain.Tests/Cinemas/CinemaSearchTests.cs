using CinePosto.Domain.Cinemas;
using CinePosto.Domain.Geo;
using CinePosto.Domain.Models;

namespace CinePosto.Domain.Tests.Cinemas;

public sealed class CinemaSearchTests
{
    private static readonly (double, double) PerugiaCentre = (43.11, 12.39);

    private static readonly Cinema[] Cinemas =
    [
        Make("clarici", "Multiplex Politeama Clarici", "Foligno", "Perugia", 42.95785, 12.7078),
        Make("uci", "UCI Cinemas Perugia", "Perugia", "Perugia", 43.0963682, 12.3553159, CinemaChains.Uci),
        Make("corciano", "The Space Cinema Corciano", "Corciano", "Perugia", 43.0866, 12.3073, CinemaChains.TheSpace),
        Make("terni", "The Space Cinema Terni", "Terni", "Terni", 42.57265, 12.63553, CinemaChains.TheSpace),
        Make("castello", "Nuovo Cinema", "Città di Castello", null, 43.46, 12.24),
    ];

    private static readonly CinemaDayProgramme[] Today =
    [
        new("uci", 9, [new(14, 0), new(20, 30)]),
        new("corciano", 7, [new(14, 30)]),
        new("terni", 7, [new(21, 0)]),
    ];

    [Fact]
    public void WithNothingAsked_EveryCinemaIsFound_ByName()
    {
        CinemaSearchResult result = Run(new());

        Assert.Equal(["clarici", "castello", "corciano", "terni", "uci"], Slugs(result));
        Assert.Equal((5, 0), (result.Total, result.OutsideRadius));
        Assert.All(result.Items, m => Assert.Null(m.DistanceKm));
    }

    [Fact]
    public void WithAPoint_TheNearestIsFirst()
    {
        CinemaSearchResult result = Run(new() { From = PerugiaCentre });

        Assert.Equal(["uci", "corciano", "clarici", "castello", "terni"], Slugs(result));
        Assert.InRange(result.Items[0].DistanceKm!.Value, 2, 4);
    }

    [Fact]
    public void ARadius_KeepsTheNearOnes_AndCountsTheOthers()
    {
        CinemaSearchResult near = Run(new() { From = PerugiaCentre, RadiusKm = 30 });
        Assert.Equal(["uci", "corciano"], Slugs(near));
        Assert.Equal(3, near.OutsideRadius);

        // The others are counted after the filters.
        CinemaSearchResult chain = Run(new() { From = PerugiaCentre, RadiusKm = 30, Chains = [CinemaChains.TheSpace] });
        Assert.Equal((1, 1), (chain.Total, chain.OutsideRadius));

        // Without a point there is nothing to measure from.
        Assert.Equal(5, Run(new() { RadiusKm = 30 }).Total);
    }

    [Theory]
    [InlineData("perugia", "clarici,corciano,uci")]
    [InlineData("CITTA", "castello")]
    [InlineData("città di", "castello")]
    [InlineData("spa ter", "terni")]
    [InlineData("  space,  corciano ", "corciano")]
    [InlineData("erugia", "")]
    [InlineData("%%", "clarici,castello,corciano,terni,uci")]
    public void ATextMatchesTheStartOfWords_OfNameCityAndProvince(string text, string expected)
    {
        Assert.Equal(expected, string.Join(',', Slugs(Run(new() { Text = text }))));
    }

    [Theory]
    [InlineData("umbria", null, null, 5)]
    [InlineData("umbria", "perugia", null, 3)]
    [InlineData("umbria", "perugia", "corciano", 1)]
    [InlineData("umbria", "terni", "corciano", 0)]
    [InlineData("umbria", null, "citta-di-castello", 1)]
    [InlineData("lazio", null, null, 0)]
    public void APlace_IsNamedByItsSlug(string region, string? province, string? city, int expected)
    {
        Assert.Equal(expected, Run(new() { Region = region, Province = province, City = city }).Total);
    }

    [Theory]
    [InlineData(CinemaChains.Uci, "uci")]
    [InlineData(CinemaChains.TheSpace, "corciano,terni")]
    [InlineData(CinemaSearchQuery.Independent, "clarici,castello")]
    public void AChain_OrNoChain_CanBeAskedFor(string chain, string expected)
    {
        Assert.Equal(expected, string.Join(',', Slugs(Run(new() { Chains = [chain] }))));
    }

    [Fact]
    public void MoreChains_AreAddedToEachOther()
    {
        Assert.Equal(["clarici", "castello", "uci"], Slugs(Run(new() { Chains = [CinemaChains.Uci, CinemaSearchQuery.Independent] })));
    }

    [Fact]
    public void TheCountOfEachChain_FollowsThePlace_ButNotTheFilters()
    {
        Assert.Equal([("uci", 1), ("the-space", 2), ("independent", 2)], Counts(new()));
        Assert.Equal([("uci", 1), ("the-space", 2), ("independent", 2)], Counts(new() { Chains = [CinemaChains.Uci], WithShowingsOnly = true }));
        Assert.Equal([("uci", 1), ("the-space", 1), ("independent", 0)], Counts(new() { From = PerugiaCentre, RadiusKm = 30 }));
        Assert.Equal([("uci", 0), ("the-space", 1), ("independent", 0)], Counts(new() { Province = "terni" }));

        static IEnumerable<(string, int)> Counts(CinemaSearchQuery query) => Run(query).Chains.Select(c => (c.Chain, c.Count));
    }

    [Fact]
    public void TheDay_GivesTheFilmsAndTheNextTime()
    {
        CinemaSearchResult result = CinemaSearch.Run(Cinemas, Today, new() { WithShowingsOnly = true }, after: new TimeOnly(14, 30));

        // A time equal to "after" is still to come; one before it is not the next.
        Assert.Equal(
            [("corciano", 7, (TimeOnly?)new TimeOnly(14, 30)), ("terni", 7, new TimeOnly(21, 0)), ("uci", 9, new TimeOnly(20, 30))],
            result.Items.Select(m => (m.Cinema.Slug, m.FilmCount, m.NextTime)));

        CinemaMatch over = CinemaSearch.Run(Cinemas, Today, new() { Text = "uci" }, after: new TimeOnly(23, 0)).Items.Single();
        Assert.Equal((9, (TimeOnly?)null), (over.FilmCount, over.NextTime));
    }

    [Fact]
    public void ByFilms_TheLargestProgrammeIsFirst_ThenTheNearest()
    {
        CinemaSearchResult result = CinemaSearch.Run(Cinemas, Today, new() { Sort = CinemaSort.Films, From = PerugiaCentre });

        Assert.Equal(["uci", "corciano", "terni", "clarici", "castello"], Slugs(result));
    }

    [Fact]
    public void AnArea_KeepsWhatIsInside()
    {
        CinemaSearchResult result = Run(new() { Bounds = new GeoBounds(12.3, 43, 12.4, 43.2) });

        Assert.Equal(["corciano", "uci"], Slugs(result));
    }

    [Fact]
    public void APage_HasItsShare_AndTheTotalIsOfAllPages()
    {
        CinemaSearchResult last = Run(new() { Page = 3, PageSize = 2 });
        Assert.Equal(["uci"], Slugs(last));
        Assert.Equal(5, last.Total);

        Assert.Empty(Run(new() { Page = int.MaxValue, PageSize = 1000 }).Items);
    }

    [Theory]
    [InlineData(12, 42, 13, 43, true)]
    [InlineData(13, 42, 12, 43, false)]
    [InlineData(12, 43, 13, 42, false)]
    [InlineData(12, 42, 13, 91, false)]
    [InlineData(double.NaN, 42, 13, 43, false)]
    public void Bounds_AreValidWhenTheyAreARectangleOfTheEarth(double west, double south, double east, double north, bool expected)
    {
        Assert.Equal(expected, new GeoBounds(west, south, east, north).IsValid);
    }

    private static CinemaSearchResult Run(CinemaSearchQuery query) => CinemaSearch.Run(Cinemas, [], query);

    private static IEnumerable<string> Slugs(CinemaSearchResult result) => result.Items.Select(m => m.Cinema.Slug);

    private static Cinema Make(string slug, string name, string city, string? province, double latitude, double longitude, string? chain = null) =>
        new() { Slug = slug, Name = name, City = city, Address = "Via 1", Province = province, Latitude = latitude, Longitude = longitude, Chain = chain };
}
