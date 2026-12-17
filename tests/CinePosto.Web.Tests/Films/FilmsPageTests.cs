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
        Assert.Contains("<option value=\"Giallo\">Giallo</option>", body);
        Assert.Contains("<option value=\"uci-perugia\">UCI Cinemas Perugia</option>", body);
        Assert.DoesNotContain("films.js", body);
    }

    [Fact]
    public async Task TheFilters_AreInTheAddress_AndEachCanBeRemoved()
    {
        string body = await PageAsync("/film?genere=Giallo&cinema=uci-perugia&ordina=durata");

        Assert.Equal(["Nebbia sul Lago"], CardTitles(body));
        Assert.Contains("<option value=\"uci-perugia\" selected=\"selected\">UCI Cinemas Perugia</option>", body);
        Assert.Contains("<option value=\"durata\" selected=\"selected\">Durata</option>", body);
        Assert.Contains("<a class=\"filter-chip\" href=\"/film?cinema=uci-perugia&amp;ordina=durata\" aria-label=\"Togli il filtro Genere: Giallo\">", body);
        Assert.Contains("<a class=\"clear-all\" href=\"/film?ordina=durata\">Pulisci tutto</a>", body);
    }

    [Fact]
    public async Task TheAreaChosen_IsInTheSubtitle_InTheCount_AndInTheCinemasOffered()
    {
        string castello = await PageAsync("/film", "cp_city=Citt%C3%A0%20di%20Castello; cp_radius=15");
        Assert.Contains("<p class=\"section-sub\">A Città di Castello e dintorni, entro 15 km. Per cambiare zona usa la località in alto.</p>", castello);
        Assert.Contains("<p class=\"films-count\" aria-live=\"polite\">1 film a Città di Castello e dintorni</p>", castello);
        Assert.DoesNotContain("<option value=\"uci-perugia\"", castello);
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
        Assert.Contains("<p class=\"state-title\">Nessun film trovato</p>", body);
        Assert.Empty(CardTitles(body));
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

    [Theory]
    [InlineData("/cerca", "Inizia a digitare per cercare un film in programmazione o un cinema.")]
    [InlineData("/cerca?q=n", "Digita almeno 2 caratteri.")]
    [InlineData("/cerca?q=%3Cb%3Ezzz", "Nessun film o cinema per «&lt;b&gt;zzz».")]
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
        Assert.False(item.GetProperty("cinema").GetBoolean());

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
