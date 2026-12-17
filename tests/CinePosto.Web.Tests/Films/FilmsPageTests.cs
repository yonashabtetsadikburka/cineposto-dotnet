using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CinePosto.Web.Tests.Films;

/// <summary>
/// The page of the films and the search, as the server draws them from the fake Api of <see cref="TestSite"/>: on
/// 22 September 2026 "Nebbia sul Lago" (100 minutes, Giallo) is at UCI Perugia and at Cinema Castello, and
/// "IL GATTO DEL FARO" (90 minutes) at UCI Perugia. It is 14:37 in Rome.
/// </summary>
public sealed partial class FilmsPageTests(SiteFixture fixture) : IClassFixture<SiteFixture>
{
    private TestSite Site => fixture.Site;

    [Fact]
    public async Task TheFilms_AreDrawnOnTheServer_WithTheirCinemas()
    {
        string body = await PageAsync("/film");

        Assert.Contains("<h1 class=\"films-heading\">Film in sala oggi, martedì 22 settembre</h1>", body);
        Assert.Contains("<p class=\"films-count\" aria-live=\"polite\">2 film a Perugia e dintorni</p>", body);
        // By title; capital letters are written as a sentence.
        Assert.Equal(["Il gatto del faro", "Nebbia sul Lago"], CardTitles(body));
        Assert.Contains("<a class=\"card\" href=\"/film/nebbia-sul-lago\">", body);
        Assert.Contains("<span class=\"film-meta\">1 cinema</span>", body);
        Assert.Contains("<a class=\"day\" href=\"/film\" aria-label=\"Oggi, martedì 22 settembre\" aria-current=\"date\">", body);
        Assert.Contains("<a class=\"day\" href=\"/film?giorno=2026-09-23\" aria-label=\"mercoledì 23 settembre\">", body);
        Assert.Contains("<label class=\"choice\"><input type=\"checkbox\" name=\"genere\" value=\"Giallo\" /><span>Giallo</span></label>", body);
        Assert.Contains("<input type=\"checkbox\" name=\"cinema\" value=\"uci-perugia\" />", body);
        // The default order has no value, so it stays out of the address.
        Assert.Contains("<input type=\"radio\" name=\"ordina\" value=\"\" checked=\"checked\" /><span>Titolo</span>", body);
        Assert.Contains("<button type=\"button\" class=\"filter-button\" id=\"filtersButton\" popovertarget=\"filtersPanel\" aria-expanded=\"false\" aria-controls=\"filtersPanel\">", body);
        Assert.Contains("data-filters-apply>Mostra 2 film</button>", body);
        Assert.DoesNotContain("class=\"filter-count\"", body);
        Assert.DoesNotContain("class=\"filter-chip\"", body);
        Assert.DoesNotContain("films.js", body);
    }

    [Fact]
    public async Task TheFilters_AreInTheAddress_AndEachCanBeRemoved()
    {
        string body = await PageAsync("/film?genere=Giallo&cinema=uci-perugia&cinema=cinema-castello&ordina=durata", "cp_radius=tutta");

        Assert.Equal(["Nebbia sul Lago"], CardTitles(body));
        Assert.Contains("<input type=\"checkbox\" name=\"genere\" value=\"Giallo\" checked=\"checked\" />", body);
        Assert.Contains("<input type=\"checkbox\" name=\"cinema\" value=\"uci-perugia\" checked=\"checked\" />", body);
        Assert.Contains("<input type=\"checkbox\" name=\"cinema\" value=\"cinema-castello\" checked=\"checked\" />", body);
        Assert.Contains("<input type=\"radio\" name=\"ordina\" value=\"durata\" checked=\"checked\" />", body);
        Assert.Contains("<span class=\"filter-count\" aria-hidden=\"true\">3</span><span class=\"sr-only\">, 3 attivi</span>", body);
        Assert.Contains("<a class=\"filter-chip\" href=\"/film?cinema=uci-perugia&amp;cinema=cinema-castello&amp;ordina=durata\" aria-label=\"Rimuovi il filtro Giallo\">", body);
        Assert.Contains("<a class=\"filter-chip\" href=\"/film?genere=Giallo&amp;cinema=cinema-castello&amp;ordina=durata\" aria-label=\"Rimuovi il filtro UCI Cinemas Perugia\">", body);
        Assert.Contains("<a class=\"text-link\" href=\"/film\" data-filters-reset>Azzera</a>", body);
        Assert.Contains("data-filters-apply>Mostra 1 film</button>", body);
        Assert.Contains("<p class=\"films-count\" aria-live=\"polite\">1 film in tutta l’Umbria, nei cinema scelti</p>", body);

        Assert.Contains(">1 film, UCI Cinemas Perugia</p>", await PageAsync("/film?genere=Giallo&cinema=uci-perugia"));
    }

    [Fact]
    public async Task TheCinemas_AreGroupedByChain_WithTheirDistance()
    {
        string body = await PageAsync("/film", "cp_city=Perugia; cp_radius=50");

        string uci = "<div class=\"choice-section\" role=\"group\" aria-label=\"UCI\">";
        string independents = "<div class=\"choice-section\" role=\"group\" aria-label=\"Indipendenti\">";
        Assert.True(body.IndexOf(uci, StringComparison.Ordinal) < body.IndexOf(independents, StringComparison.Ordinal));
        Assert.Contains("<span class=\"choice-row-name\">UCI Cinemas Perugia</span><span class=\"choice-row-detail\">Perugia, nella tua città</span>", body);
        Assert.Matches("<span class=\"choice-row-name\">Cinema Castello</span><span class=\"choice-row-detail\">Città di Castello, a [0-9,]+ km</span>", body);
        // A chain without cinemas in the area has no group.
        Assert.DoesNotContain("aria-label=\"The Space\"", body);
    }

    [Fact]
    public async Task TheAreaChosen_IsInTheSubtitle_InTheCount_AndInTheCinemasOffered()
    {
        string castello = await PageAsync("/film", "cp_city=Citt%C3%A0%20di%20Castello; cp_radius=15");
        Assert.Contains("<p class=\"section-sub\">A Città di Castello e dintorni, entro 15 km. Per cambiare zona usa la località in alto.</p>", castello);
        Assert.Contains("<p class=\"films-count\" aria-live=\"polite\">1 film a Città di Castello e dintorni</p>", castello);
        Assert.DoesNotContain("value=\"uci-perugia\"", castello);
        // The city is chosen at the top only.
        Assert.DoesNotContain("<label>Città", castello);

        string region = await PageAsync("/film", "cp_radius=tutta");
        Assert.Contains("<p class=\"section-sub\">In tutta l’Umbria. Per cambiare zona usa la località in alto.</p>", region);
        Assert.Contains("<p class=\"films-count\" aria-live=\"polite\">2 film in tutta l’Umbria</p>", region);
        Assert.Contains("<span class=\"film-meta\">2 cinema</span>", region);

        string english = await PageAsync("/film", "cp_lang=en");
        Assert.Contains(">2 films in and around Perugia</p>", english);
    }

    [Fact]
    public async Task NothingPassesTheFilters_TheEmptyStateSaysSo()
    {
        string body = await PageAsync("/film?genere=Giallo&cinema=uci-perugia&giorno=2026-09-24");

        Assert.Contains("<input type=\"hidden\" name=\"giorno\" value=\"2026-09-24\" />", body);
        Assert.Contains("<p class=\"state-title\">Nessun film con questi filtri</p>", body);
        Assert.Contains("<a class=\"btn\" href=\"/film?giorno=2026-09-24\">Azzera i filtri</a>", body);
        Assert.Empty(CardTitles(body));

        body = await PageAsync("/film?genere=Giallo&cinema=cinema-castello&ordina=orario", "cp_radius=tutta");
        Assert.Equal(["Nebbia sul Lago"], CardTitles(body));
    }

    [Fact]
    public async Task TheSearch_FindsFilmsAndCinemas_OnTheServer()
    {
        string body = await PageAsync("/cerca?q=NEBBIA");

        Assert.Contains("<input id=\"q\" name=\"q\" type=\"search\" value=\"NEBBIA\"", body);
        Assert.Contains("<a class=\"result\" href=\"/film/nebbia-sul-lago\">", body);
        Assert.Contains("<span class=\"result-title\">Nebbia sul Lago</span><span class=\"result-meta\">100 min</span>", body);
        Assert.Contains("<p class=\"sr-only\" role=\"status\">1 risultato</p>", body);

        string cinemas = await PageAsync("/cerca?q=perugia");
        Assert.Contains("<a class=\"result\" href=\"/cinema/uci-perugia\">", cinemas);
    }

    [Fact]
    public async Task TheSearch_FindsCities_AndOpensTheirCinemas()
    {
        string body = await PageAsync("/cerca?q=castello");

        Assert.Contains("<a class=\"result\" href=\"/cinema/umbria/perugia/citta-di-castello\">", body);
        Assert.Contains("<span class=\"result-title\">Città di Castello</span><span class=\"result-meta\">Provincia di Perugia, 1 cinema</span>", body);
        Assert.Contains("2 risultati</p>", body);

        (_, string json, _) = await Site.GetAsync("/cerca?handler=suggest&q=castello");
        using JsonDocument suggested = JsonDocument.Parse(json);
        JsonElement[] items = [.. suggested.RootElement.EnumerateArray()];
        Assert.Equal(["/cinema/umbria/perugia/citta-di-castello", "/cinema/cinema-castello"], items.Select(i => i.GetProperty("href").GetString()));
        Assert.Equal([true, false], items.Select(i => i.GetProperty("city").GetBoolean()));
    }

    [Fact]
    public async Task TheBoxOfTheHeader_SaysThatItFindsCitiesToo()
    {
        Assert.Contains("placeholder=\"Cerca un film, un cinema o una città\"", await PageAsync("/"));
    }

    [Theory]
    [InlineData("/cerca", "Inizia a digitare per cercare un film in programmazione, un cinema o una città.")]
    [InlineData("/cerca?q=n", "Digita almeno 2 caratteri.")]
    [InlineData("/cerca?q=%3Cb%3Ezzz", "Nessun film, cinema o città per «&lt;b&gt;zzz».")]
    public async Task TheSearch_SaysWhatIsMissing(string path, string text)
    {
        Assert.Contains(text, await PageAsync(path));
    }

    [Fact]
    public async Task TheBoxOfTheHeader_GetsItsFirstResultsAsJson()
    {
        (HttpStatusCode status, string body, HttpResponseMessage response) = await Site.GetAsync("/cerca?handler=suggest&q=gatto");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using JsonDocument json = JsonDocument.Parse(body);
        JsonElement item = Assert.Single(json.RootElement.EnumerateArray());
        Assert.Equal("/film/il-gatto-del-faro", item.GetProperty("href").GetString());
        Assert.Equal("Il gatto del faro", item.GetProperty("title").GetString());
        Assert.Equal("90 min", item.GetProperty("detail").GetString());
        Assert.False(item.GetProperty("city").GetBoolean());

        (_, string tooShort, _) = await Site.GetAsync("/cerca?handler=suggest&q=g");
        Assert.Equal("[]", tooShort);
    }

    private static List<string> CardTitles(string body) =>
        [.. CardTitle().Matches(body).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value))];

    [GeneratedRegex("<span class=\"card-title\">(.*?)</span>")]
    private static partial Regex CardTitle();

    private async Task<string> PageAsync(string path, string? cookie = null)
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync(path, cookie);
        Assert.Equal(HttpStatusCode.OK, status);
        return body;
    }
}
