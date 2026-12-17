using System.Net;
using System.Text.RegularExpressions;
using CinePosto.Web.Cinemas;

namespace CinePosto.Web.Tests.Cinemas;

/// <summary>
/// The map view as the server draws it: the list beside the map, which works without the map, and the cards that the
/// script shows on it. The cinemas are those of <see cref="CinemasPageTests"/>.
/// </summary>
public sealed partial class MapPageTests(SiteFixture fixture) : IClassFixture<SiteFixture>
{
    private const string InPerugia = "cp_city=Perugia";
    private const string AroundPerugia = "12.2,43,12.5,43.2";

    [Fact]
    public async Task TheRows_AreLinksToTheCinemas_WithTheirPointAndTheirCard()
    {
        string body = await PageAsync("/cinema?vista=mappa", InPerugia);

        Assert.Equal(["uci-perugia"], Rows(body));
        Assert.Matches("<a class=\"map-row\" href=\"/cinema/uci-perugia\" data-cinema=\"uci-perugia\" data-name=\"UCI Cinemas Perugia\" data-lat=\"43\\.[0-9]+\" data-lon=\"12\\.[0-9]+\">", body);
        Assert.Contains(">1 cinema entro 30 km da Perugia</p>", body);
        Assert.Contains("<span class=\"ticket is-next\" aria-hidden=\"true\">15:20</span>", body);
        Assert.Matches("href=\"https://www\\.google\\.com/maps/dir/\\?api=1&amp;destination=43\\.[0-9]+,12\\.[0-9]+\"", body);
        Assert.Matches("data-from=\"43\\.[0-9]+,12\\.[0-9]+\"", body);
        // Without the script there is no map: its place is not shown empty.
        Assert.Matches("<div class=\"map-stage\"[^>]* hidden>", body);
    }

    [Fact]
    public async Task AnArea_FindsWhatIsInIt_WhateverTheRadius()
    {
        string body = await PageAsync($"/cinema?vista=mappa&area={AroundPerugia}");
        Assert.Equal(["uci-perugia"], Rows(body));
        Assert.Contains(">1 cinema in quest’area</p>", body);

        string castello = await PageAsync("/cinema?vista=mappa&area=12.1,43.4,12.4,43.6", InPerugia);
        Assert.Equal(["cinema-castello"], Rows(castello));
    }

    [Fact]
    public async Task TheFilters_KeepTheArea_AndTheListLeavesIt()
    {
        string body = await PageAsync($"/cinema?vista=mappa&catena=uci&catena=the-space&area={AroundPerugia}");
        string filters = Part(body[body.IndexOf("id=\"filtersPanel\"", StringComparison.Ordinal)..], "<form method=\"get\"");

        Assert.Contains($"name=\"area\" value=\"{AroundPerugia}\"", filters);
        Assert.Contains("name=\"vista\" value=\"mappa\"", filters);
        Assert.Contains("name=\"catena\" value=\"uci\" checked=\"checked\"", filters);
        Assert.Contains("name=\"oggi\" value=\"1\" />", filters);
        Assert.Contains("data-filters-apply>Mostra 1 cinema</button>", filters);
        // The order is of the list only.
        Assert.DoesNotContain("name=\"ordina\"", filters);
        Assert.Contains("aria-label=\"Rimuovi il filtro UCI\"", body);
        Assert.Contains("name=\"catena\" value=\"the-space\" checked=\"checked\"", filters);
        Assert.DoesNotContain("cinemas-search", body);
        Assert.Contains("<a href=\"/cinema?catena=uci&amp;catena=the-space\">Elenco</a>", body);
    }

    [Fact]
    public async Task OnTheMapOfACinema_ShowsItsSurroundings_EvenFarFromTheVisitor()
    {
        string body = await PageAsync("/cinema?vista=mappa&cinema=cinema-castello", InPerugia);

        Assert.Equal(["cinema-castello"], Rows(body));
        Assert.Contains("data-wanted=\"cinema-castello\"", body);
    }

    [Fact]
    public async Task AnEmptyArea_SaysWhatToDo()
    {
        string body = await PageAsync("/cinema?vista=mappa&oggi=1&area=8,45,9,46");

        Assert.Empty(Rows(body));
        Assert.Contains("Nessun cinema in quest’area", body);
        Assert.Contains("href=\"/cinema?area=8%2C45%2C9%2C46&amp;vista=mappa\">Azzera i filtri</a>", body);
    }

    [Fact]
    public async Task TooManyCinemas_AreCut_AndThePageSaysSo()
    {
        await using TestSite site = await TestSite.StartAsync(manyCinemas: true);

        (_, string body, _) = await site.GetAsync("/cinema?vista=mappa&raggio=tutti");

        Assert.Equal(200, Rows(body).Count);
        Assert.Contains("Ne vedi 200 su 250", body);
    }

    [Theory]
    [InlineData("12.1,42.9,12.7,43.3", true)]
    [InlineData("-180,-90,180,90", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("12.1,42.9,12.7", false)]
    [InlineData("12.7,42.9,12.1,43.3", false)]
    [InlineData("12.1,42.9,12.7,91", false)]
    [InlineData("12.1,42.9,12.7,x", false)]
    [InlineData("NaN,42.9,12.7,43", false)]
    [InlineData("12.1,42.9,1e1,43", false)]
    public void AnArea_IsARectangleOfTheEarth_OrIsIgnored(string? text, bool valid)
    {
        Assert.Equal(valid ? text : null, MapArea.Parse(text)?.ToString());
    }

    private async Task<string> PageAsync(string path, string? cookie = null)
    {
        (HttpStatusCode status, string body, _) = await fixture.Site.GetAsync(path, cookie);
        Assert.Equal(HttpStatusCode.OK, status);
        return body;
    }

    private static string Part(string body, string start)
    {
        string rest = body[body.IndexOf(start, StringComparison.Ordinal)..];
        return rest[..rest.IndexOf("</form>", StringComparison.Ordinal)];
    }

    private static List<string> Rows(string body) => [.. RowSlugs().Matches(body).Select(m => m.Groups[1].Value)];

    [GeneratedRegex("<a class=\"map-row\"[^>]* data-cinema=\"([^\"]+)\"")]
    private static partial Regex RowSlugs();
}
