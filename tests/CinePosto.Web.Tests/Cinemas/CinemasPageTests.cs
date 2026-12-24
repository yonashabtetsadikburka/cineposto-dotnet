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
        Assert.Contains("id=\"side-distanza\" aria-pressed=\"true\"", body);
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

    [Theory]
    [InlineData("/cinema?q=citt%C3%A0&ordina=nome")]
    [InlineData("/cinema?vista=mappa&q=citt%C3%A0")]
    [InlineData("/cinema/umbria?q=%20citt%C3%A0%20")]
    public async Task AnOldSearch_GoesToTheSearchOfTheSite(string path)
    {
        (HttpStatusCode status, _, HttpResponseMessage response) = await Site.GetAsync(path);

        Assert.Equal(HttpStatusCode.Redirect, status);
        Assert.Equal("/cerca?q=citt%C3%A0", response.Headers.Location?.OriginalString);
        Assert.DoesNotContain("cinemas-search", await PageAsync("/cinema"));
    }

    [Theory]
    [InlineData("/cinema?catena=uci", "UCI Cinemas Perugia")]
    [InlineData("/cinema?catena=indipendenti&raggio=tutti", "Cinema Castello")]
    [InlineData("/cinema?catena=indipendenti&catena=uci&ordina=nome&raggio=tutti", "Cinema Castello,UCI Cinemas Perugia")]
    [InlineData("/cinema?catena=the-space&raggio=tutti", "")]
    [InlineData("/cinema?oggi=1&ordina=film&raggio=tutti", "UCI Cinemas Perugia,Cinema Castello")]
    [InlineData("/cinema?catena=odeon&ordina=x&raggio=7&pagina=zero", "UCI Cinemas Perugia")]
    public async Task TheFilters_AreInTheAddress_AndUnknownValuesAreIgnored(string path, string expected)
    {
        Assert.Equal(expected, string.Join(',', Names(await PageAsync(path))));
    }

    [Fact]
    public async Task ThePanelOfPhones_HasTheFiltersOfTheList()
    {
        string body = await PageAsync("/cinema?catena=indipendenti&catena=uci&oggi=1&ordina=nome", InPerugia);
        string panel = body[body.IndexOf("id=\"filtersPanel\"", StringComparison.Ordinal)..];

        Assert.Contains("name=\"catena\" value=\"indipendenti\" checked=\"checked\" /><span class=\"check-text\">Indipendenti</span><span class=\"choice-count\">0</span>", panel);
        Assert.Contains("name=\"catena\" value=\"uci\" checked=\"checked\" /><span class=\"check-text\">UCI</span><span class=\"choice-count\">1</span>", panel);
        Assert.Contains("name=\"ordina\" value=\"nome\" checked=\"checked\"", panel);
        Assert.Contains("data-filters-apply>Mostra 1 cinema</button>", panel);
        Assert.Contains("href=\"/cinema?catena=uci&amp;oggi=1&amp;ordina=nome\" aria-label=\"Rimuovi il filtro Indipendenti\"", panel);
        Assert.Contains("href=\"/cinema\" data-filters-reset>", panel);
    }

    [Fact]
    public async Task TheSideColumn_HasTheFilters_AsFormsThatWorkWithoutScripts()
    {
        string side = Side(await PageAsync("/cinema?catena=uci&ordina=nome", InPerugia + "; cp_radius=50"));

        // UCI is on: its form is the list without it. The others are added to it.
        Assert.Equal("ordina=nome", Form(side, "side-uci", "role=\"checkbox\" aria-checked=\"true\""));
        Assert.Equal("catena=uci&catena=indipendenti&ordina=nome", Form(side, "side-indipendenti", "role=\"checkbox\" aria-checked=\"false\""));
        Assert.Equal("catena=uci&oggi=1&ordina=nome", Form(side, "side-oggi", "role=\"checkbox\" aria-checked=\"false\""));
        Assert.Equal("catena=uci&ordina=film", Form(side, "side-film", "aria-pressed=\"false\""));
        Assert.Equal("catena=uci", Form(side, "side-distanza", "aria-pressed=\"false\""));
        // The counts are of the area, whatever the filters.
        Assert.Equal(["1", "0", "1"], Counts().Matches(side).Select(m => m.Groups[1].Value));
        Assert.Contains("href=\"/cinema?ordina=nome\">Azzera i filtri</a>", side);

        // An order is not a filter: there is nothing to clear.
        Assert.DoesNotContain("Azzera i filtri", Side(await PageAsync("/cinema?ordina=nome")));
    }

    [Fact]
    public async Task Explore_CountsTheCinemasOfEachPlace()
    {
        string body = await PageAsync("/cinema", InPerugia);
        string explore = body[body.IndexOf("<nav class=\"explore\"", StringComparison.Ordinal)..];

        Assert.Contains("<span>Tutta Italia</span><span class=\"explore-count\">2</span>", explore);
        Assert.Contains("<span>Umbria</span><span class=\"explore-count\">2</span>", explore);
        Assert.Contains("<span>Provincia di Perugia</span><span class=\"explore-count\">2</span>", explore);
    }

    [Fact]
    public async Task NothingFound_OffersToClearTheFilters()
    {
        string body = await PageAsync("/cinema?catena=the-space&ordina=nome");

        Assert.Contains("Nessun cinema trovato", body);
        Assert.Contains("<a class=\"btn\" href=\"/cinema?ordina=nome\">Azzera i filtri</a>", body);
    }

    [Fact]
    public async Task APlace_HasItsOwnAddress_WithBreadcrumbs()
    {
        string region = await PageAsync("/cinema/umbria");
        Assert.Contains("Umbria, tutti i cinema</h1>", region);
        Assert.Equal(2, Names(region).Count);

        string city = await PageAsync("/cinema/umbria/perugia/citta-di-castello", InPerugia);
        Assert.Contains("Cinema a Città di Castello</h1>", city);
        Assert.Contains("<title>Cinema a Città di Castello - CinePosto</title>", city);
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
        await using TestSite site = await TestSite.StartAsync(manyCinemas: true);

        (_, string first, _) = await site.GetAsync("/cinema?raggio=tutti");
        Assert.Equal(24, Names(first).Count);
        Assert.Contains("Pagina 1 di 3", first);
        Assert.Contains("rel=\"next\" href=\"/cinema?raggio=tutti&amp;pagina=2\"", first);
        Assert.DoesNotContain("rel=\"prev\"", first);

        (_, string last, _) = await site.GetAsync("/cinema?raggio=tutti&pagina=3");
        Assert.Equal("Copia 49", Names(last)[0]);
        Assert.Equal(12, Names(last).Count);
        Assert.DoesNotContain("rel=\"next\"", last);
        // A new choice starts from the first page.
        Assert.DoesNotContain("name=\"pagina\"", last);
    }

    [Fact]
    public async Task TheSwitch_KeepsThePlaceAndTheFilters()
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

    private static string Side(string body)
    {
        string rest = body[body.IndexOf("data-side-filters", StringComparison.Ordinal)..];
        return rest[..rest.IndexOf("</section>", StringComparison.Ordinal)];
    }

    /// <summary>The fields that the form of a choice sends. The state of the choice has to be the given one.</summary>
    private static string Form(string side, string id, string state)
    {
        string form = side[..side.IndexOf($"id=\"{id}\" {state}", StringComparison.Ordinal)];
        form = form[form.LastIndexOf("<form", StringComparison.Ordinal)..];
        return string.Join('&', HiddenFields().Matches(form).Select(m => $"{m.Groups[1].Value}={m.Groups[2].Value}"));
    }

    [GeneratedRegex("<input type=\"hidden\" name=\"([^\"]+)\" value=\"([^\"]*)\" />")]
    private static partial Regex HiddenFields();

    [GeneratedRegex("<span class=\"choice-count\">([0-9]+)</span>")]
    private static partial Regex Counts();

    private static List<string> Names(string body) => [.. TileNames().Matches(body).Select(m => m.Groups[1].Value)];

    [GeneratedRegex("<h2 class=\"film-cinema-name\"><a href=\"/cinema/[^\"]+\">([^<]+)</a>")]
    private static partial Regex TileNames();
}
