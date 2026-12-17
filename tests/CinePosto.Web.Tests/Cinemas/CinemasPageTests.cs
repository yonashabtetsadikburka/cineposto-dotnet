using System.Net;
using System.Text.RegularExpressions;
using CinePosto.Web.Cinemas;

namespace CinePosto.Web.Tests.Cinemas;

/// <summary>
/// The list of cinemas as the server draws it, from the fake Api of <see cref="TestSite"/>: UCI Cinemas Perugia (two
/// films on 22 September 2026, the next at 15:20) and Cinema Castello in Città di Castello, about 41 km away (one film
/// at 18:00). It is 14:37 in Rome.
/// </summary>
public sealed partial class CinemasPageTests(SiteFixture fixture) : IClassFixture<SiteFixture>
{
    private const string InPerugia = "cp_city=Perugia";

    private TestSite Site => fixture.Site;

    [Fact]
    public async Task WithoutAChoice_TheListIsAroundTheDefaultCity()
    {
        string body = await PageAsync("/cinema");
        string chosen = await PageAsync("/cinema", InPerugia);

        // Never the whole of Italy: the largest city of the region, as if it had been chosen.
        Assert.Equal(Names(chosen), Names(body));
        Assert.Equal(["UCI Cinemas Perugia"], Names(body));
        Assert.Contains(" km", body);
        Assert.Contains("name=\"ordina\" value=\"distanza\" aria-pressed=\"true\"", body);
    }

    [Fact]
    public async Task ACard_SaysWhereTheCinemaIs_AndWhatItShowsToday()
    {
        string body = await PageAsync("/cinema", InPerugia);

        Assert.Contains("<p class=\"cinema-tile-place\">Perugia, nella tua città</p>", body);
        Assert.Contains("<p class=\"film-cinema-sub\">Viale Centova, 1/D</p>", body);
        Assert.Contains("<p class=\"cinema-tile-today\">Oggi 2 film, il prossimo alle 15:20</p>", body);
        Assert.Contains("<p class=\"film-cinema-sub\">UCI</p>", body);
        Assert.Contains("href=\"/cinema?vista=mappa&amp;cinema=uci-perugia\"", body);
    }

    [Fact]
    public async Task TheListIsTheArea_AndCanBeWidened_ForEveryPage()
    {
        string near = await PageAsync("/cinema?catena=indipendenti", InPerugia);
        Assert.Contains("Cinema vicino a Perugia</h1>", near);
        Assert.Contains(">0 cinema entro 30 km da Perugia</p>", near);
        // Not a link: the new distance is remembered. The filters stay.
        Assert.Contains("<input type=\"hidden\" name=\"ritorno\" value=\"/cinema?catena=indipendenti\" />", near);
        Assert.Contains("name=\"raggio\" value=\"50\">Allarga la ricerca a 50 km</button>", near);

        string wider = await PageAsync("/cinema", InPerugia + "; cp_radius=50");
        Assert.Contains(">2 cinema entro 50 km da Perugia</p>", wider);
        Assert.Equal(["UCI Cinemas Perugia", "Cinema Castello"], Names(wider));
        Assert.DoesNotContain("Allarga la ricerca", wider);
    }

    [Fact]
    public async Task TheWholeRegion_IsAnAreaToo_AndItalyIsBrowsing()
    {
        string region = await PageAsync("/cinema", InPerugia + "; cp_radius=tutta");
        Assert.Contains("Umbria, tutti i cinema</h1>", region);
        Assert.Contains(">2 cinema in tutta l’Umbria, distanze da Perugia</p>", region);
        Assert.Contains("<span aria-current=\"page\">Umbria</span>", region);

        Assert.Matches("<a href=\"/cinema\\?raggio=tutti\">Italia</a>", await PageAsync("/cinema", InPerugia));
        string all = await PageAsync("/cinema?raggio=tutti", InPerugia);
        Assert.Contains("Tutti i cinema</h1>", all);
        Assert.Contains(">2 cinema</p>", all);
        // A new area leaves the list of Italy, which it would not change.
        Assert.Contains("name=\"ritorno\" value=\"/cinema\" />", all);
    }

    [Fact]
    public async Task ASearch_LooksEverywhere_AndKeepsTheOtherChoices()
    {
        string body = await PageAsync("/cinema?q=citt%C3%A0&ordina=nome", InPerugia);

        Assert.Equal(["Cinema Castello"], Names(body));
        Assert.Contains(">1 cinema per “città”</p>", body);
        Assert.Contains("value=\"città\"", body);
        Assert.Contains("<input type=\"hidden\" name=\"ordina\" value=\"nome\" />", body);
        Assert.Contains("name=\"ordina\" value=\"nome\" aria-pressed=\"true\"", body);
    }

    [Theory]
    [InlineData("/cinema?catena=uci", "UCI Cinemas Perugia")]
    [InlineData("/cinema?catena=indipendenti&raggio=tutti", "Cinema Castello")]
    [InlineData("/cinema?oggi=1&ordina=film&raggio=tutti", "UCI Cinemas Perugia,Cinema Castello")]
    [InlineData("/cinema?catena=odeon&ordina=x&raggio=7&pagina=zero", "UCI Cinemas Perugia")]
    public async Task TheFilters_AreInTheAddress_AndUnknownValuesAreIgnored(string path, string expected)
    {
        Assert.Equal(expected, string.Join(',', Names(await PageAsync(path))));
    }

    [Fact]
    public async Task ThePanelOfPhones_HasTheFiltersOfTheList_AndKeepsTheSearch()
    {
        string body = await PageAsync("/cinema?q=castello&catena=indipendenti&oggi=1&ordina=nome", InPerugia);
        string panel = body[body.IndexOf("id=\"filtersPanel\"", StringComparison.Ordinal)..];

        Assert.Contains("<input type=\"hidden\" name=\"q\" value=\"castello\" />", panel);
        Assert.Contains("name=\"catena\" value=\"indipendenti\" checked=\"checked\"", panel);
        Assert.Contains("name=\"ordina\" value=\"nome\" checked=\"checked\"", panel);
        Assert.Contains("data-filters-apply>Mostra 1 cinema</button>", panel);
        Assert.Contains("href=\"/cinema?q=castello&amp;oggi=1&amp;ordina=nome\" aria-label=\"Rimuovi il filtro Indipendenti\"", panel);
        Assert.Contains("href=\"/cinema?q=castello\" data-filters-reset>", panel);
    }

    [Fact]
    public async Task NothingFound_OffersToStartAgain_AndTheTextIsEscaped()
    {
        string body = await PageAsync("/cinema?q=%3Cb%3Ex");

        Assert.Contains("Nessun cinema trovato", body);
        Assert.Contains("<a class=\"btn\" href=\"/cinema\">Azzera ricerca e filtri</a>", body);
        Assert.DoesNotContain("<b>x", body);
    }

    [Fact]
    public async Task APlace_HasItsOwnAddress_WithBreadcrumbs()
    {
        string region = await PageAsync("/cinema/umbria");
        Assert.Contains("Umbria, tutti i cinema</h1>", region);
        Assert.Equal(2, Names(region).Count);

        string city = await PageAsync("/cinema/umbria/perugia/citta-di-castello", InPerugia);
        Assert.Contains("Cinema a Città di Castello</h1>", city);
        Assert.Contains("<title>Cinema a Città di Castello — CinePosto</title>", city);
        Assert.Contains("<a href=\"/cinema/umbria/perugia\">Provincia di Perugia</a>", city);
        Assert.Contains("<span aria-current=\"page\">Città di Castello</span>", city);
        // A place is not cut by the distance from the visitor.
        Assert.Equal(["Cinema Castello"], Names(city));
        Assert.Contains("action=\"/cinema/umbria/perugia/citta-di-castello\"", city);
    }

    [Theory]
    [InlineData("/cinema/lazio")]
    [InlineData("/cinema/umbria/terni")]
    [InlineData("/cinema/umbria/perugia/roma")]
    [InlineData("/cinema/Umbria")]
    [InlineData("/cinema/uci-perugia/perugia")]
    [InlineData("/cinema?pagina=2")]
    public async Task APlaceWithoutCinemas_OrAPageThatDoesNotExist_IsNotFound(string path)
    {
        (HttpStatusCode status, _, _) = await Site.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    [Fact]
    public async Task ManyCinemas_AreOnPages()
    {
        string first = await PageAsync("/cinema?q=molti");
        Assert.Equal(24, Names(first).Count);
        Assert.Contains("Pagina 1 di 3", first);
        Assert.Contains("rel=\"next\" href=\"/cinema?q=molti&amp;pagina=2\"", first);
        Assert.DoesNotContain("rel=\"prev\"", first);

        string last = await PageAsync("/cinema?q=molti&pagina=3");
        Assert.Equal("Copia 49", Names(last)[0]);
        Assert.Equal(12, Names(last).Count);
        Assert.DoesNotContain("rel=\"next\"", last);
        // A new choice starts from the first page.
        Assert.DoesNotContain("name=\"pagina\"", last);
    }

    [Fact]
    public async Task TheSwitch_KeepsThePlaceAndTheSearch()
    {
        string body = await PageAsync("/cinema/umbria?catena=uci");

        Assert.Contains("<a href=\"/cinema/umbria?catena=uci&amp;vista=mappa\">Mappa</a>", body);
    }

    [Fact]
    public async Task WhenTheApiIsDown_ThePageSaysSo()
    {
        await using TestSite site = await TestSite.StartAsync(apiDown: true);

        (HttpStatusCode status, _, _) = await site.GetAsync("/cinema");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
    }

    private async Task<string> PageAsync(string path, string? cookie = null)
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync(path, cookie);
        Assert.Equal(HttpStatusCode.OK, status);
        return body;
    }

    private static List<string> Names(string body) => [.. TileNames().Matches(body).Select(m => m.Groups[1].Value)];

    [GeneratedRegex("<h2 class=\"film-cinema-name\"><a href=\"/cinema/[^\"]+\">([^<]+)</a>")]
    private static partial Regex TileNames();
}
