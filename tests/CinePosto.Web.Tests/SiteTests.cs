using System.Net;
using System.Text.RegularExpressions;

namespace CinePosto.Web.Tests;

/// <summary>One site and one fake Api for the whole class: the tests only read, except for cookies they send themselves.</summary>
public sealed class SiteFixture : IAsyncLifetime
{
    public TestSite Site { get; private set; } = null!;

    public async Task InitializeAsync() => Site = await TestSite.StartAsync();

    public async Task DisposeAsync() => await Site.DisposeAsync();
}

public sealed partial class SiteTests(SiteFixture fixture) : IClassFixture<SiteFixture>
{
    private TestSite Site => fixture.Site;

    [Theory]
    [InlineData("/", "home", "Oggi")]
    [InlineData("/film", "films", "Film")]
    [InlineData("/cinema", "cinemas", "Cinema")]
    [InlineData("/cinema?vista=mappa", "map", "Cinema")]
    [InlineData("/cerca?q=nebbia", "search", null)]
    public async Task EveryAddress_IsAPageOfItsOwn(string path, string page, string? currentMenuEntry)
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains($"data-page=\"{page}\"", body);
        Assert.Contains("<html lang=\"it\" data-theme=\"dark\">", body);
        string menu = body[body.IndexOf("<nav class=\"site-nav\"", StringComparison.Ordinal)..];
        menu = menu[..menu.IndexOf("</nav>", StringComparison.Ordinal)];
        string[] current = [.. CurrentMenuEntries().Matches(menu).Select(m => m.Groups[1].Value)];
        Assert.Equal(currentMenuEntry is null ? [] : [currentMenuEntry], current);
    }

    [Fact]
    public async Task TheMenu_HasNoMapEntry_TheMapIsAViewOfTheCinemas()
    {
        (_, string list, _) = await Site.GetAsync("/cinema");
        (_, string map, _) = await Site.GetAsync("/cinema?vista=mappa");

        Assert.DoesNotContain(">Mappa</a>\n      </nav>", list);
        Assert.Matches(new Regex("<a href=\"/cinema\" aria-current=\"page\">Elenco</a>"), list);
        Assert.Matches(new Regex("<a href=\"/cinema\\?vista=mappa\" aria-current=\"page\">Mappa</a>"), map);
        // The map library is loaded only by the map view.
        Assert.DoesNotContain("leaflet.js", list);
        Assert.Contains("<script src=\"/vendor/leaflet/leaflet.js\">", map);
        // It is served by the app, not by someone else.
        Assert.DoesNotContain("unpkg", map);
    }

    [Fact]
    public async Task AFilm_HasItsTitleInTheHeadAndItsSlugForTheScript()
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync($"/film/{TestSite.KnownFilm}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("<title>Nebbia sul Lago — CinePosto</title>", body);
        Assert.Contains($"data-slug=\"{TestSite.KnownFilm}\"", body);
        // The text of the Api is written escaped.
        Assert.Contains("content=\"Una trama &lt;inventata&gt; per i test.\"", body);
    }

    [Theory]
    [InlineData("/film/non-esiste")]
    [InlineData("/cinema/non-esiste")]
    [InlineData("/pagina/che/non/esiste")]
    [InlineData("/tests/i18n.test.mjs")]
    public async Task AnUnknownAddress_IsARealNotFound(string path)
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Contains("<h1 class=\"state-title\">Pagina non trovata</h1>", body);
        Assert.Contains("data-page=\"error\"", body);
    }

    [Fact]
    public async Task ACinema_HasItsNameInTheTitle()
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync("/cinema/uci-perugia");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("<title>UCI Cinemas Perugia — CinePosto</title>", body);
        Assert.Contains("data-page=\"cinema\" data-slug=\"uci-perugia\"", body);
    }

    [Fact]
    public async Task ThePages_AreNotIndexedByDefault()
    {
        (_, string body, HttpResponseMessage response) = await Site.GetAsync("/");

        Assert.Contains("<meta name=\"robots\" content=\"noindex\" />", body);
        Assert.Equal("noindex", Assert.Single(response.Headers.GetValues("X-Robots-Tag")));
        Assert.DoesNotContain("rel=\"canonical\"", body);
    }

    [Fact]
    public async Task TheStaticFiles_AreServedAndRevalidated()
    {
        (HttpStatusCode status, string body, HttpResponseMessage response) = await Site.GetAsync("/i18n/it.json");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("\"nav.home\"", body);
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task TheCatalog_IsForwardedToTheApiWithItsQuery()
    {
        (HttpStatusCode status, string body, HttpResponseMessage response) = await Site.GetAsync("/api/v1/showings?date=2026-09-22&cinema=uci-perugia");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("\"query\":\"?date=2026-09-22&cinema=uci-perugia\"", body);
    }

    [Fact]
    public async Task ANotFoundOfTheApi_IsForwardedAsItIs()
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync("/api/v1/films/non-esiste");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("{\"code\":\"film_not_found\"}", body);
    }

    [Fact]
    public async Task TheAdminEndpoints_AreNotReachableThroughTheSite()
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync("/api/v1/admin/dataset-info");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.DoesNotContain("showings", body);
    }

    [Fact]
    public async Task ThePreferences_AreSavedInCookiesAndUsedByTheNextPage()
    {
        HttpResponseMessage response = await PostPreferencesAsync(("lingua", "en"), ("tema", "light"), ("citta", "Città di Castello"), ("ritorno", "/film?x=1"));

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal("/film?x=1", response.Headers.Location?.OriginalString);
        string cookies = string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        Assert.All(response.Headers.GetValues("Set-Cookie"), c => Assert.Contains("samesite=lax", c, StringComparison.OrdinalIgnoreCase));

        (_, string body, _) = await Site.GetAsync("/film", cookies);
        Assert.Contains("<html lang=\"en\" data-theme=\"light\">", body);
        Assert.Contains("<title>Films showing — CinePosto</title>", body);
        Assert.Contains("<option value=\"Città di Castello\" selected=\"selected\">Città di Castello</option>", body);
    }

    [Fact]
    public async Task ACityWithoutCinemas_IsTheWholeRegion()
    {
        (_, string body, _) = await Site.GetAsync("/", "cp_city=Gubbio");

        Assert.Contains("<span class=\"city-name\" aria-hidden=\"true\">Umbria</span>", body);
    }

    [Fact]
    public async Task AnEmptyCity_DeletesTheCookie()
    {
        HttpResponseMessage response = await PostPreferencesAsync(("citta", ""), ("ritorno", "/"));

        // A city and a position exclude each other: both cookies go.
        List<string> cookies = [.. response.Headers.GetValues("Set-Cookie").Order(StringComparer.Ordinal)];
        Assert.Equal(2, cookies.Count);
        Assert.StartsWith("cp_city=;", cookies[0]);
        Assert.StartsWith("cp_pos=;", cookies[1]);
        Assert.All(cookies, c => Assert.Contains("expires=Thu, 01 Jan 1970", c));
    }

    [Theory]
    [InlineData("https://example.test/")]
    [InlineData("//example.test/")]
    [InlineData("/\\example.test/")]
    [InlineData("film")]
    [InlineData("")]
    public async Task AReturnAddressOutsideTheSite_GoesToTheHome(string returnUrl)
    {
        HttpResponseMessage response = await PostPreferencesAsync(("tema", "light"), ("ritorno", returnUrl));

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task NearMe_KeepsTheRoundedPosition_AndForgetsTheCity()
    {
        HttpResponseMessage response = await PostPreferencesAsync(("lat", "43.11074"), ("lon", "12.38823"), ("ritorno", "/"));

        List<string> cookies = [.. response.Headers.GetValues("Set-Cookie").Order(StringComparer.Ordinal)];
        Assert.Equal(2, cookies.Count);
        Assert.StartsWith("cp_city=;", cookies[0]);
        Assert.StartsWith("cp_pos=43.11%2C12.39;", cookies[1]);
        Assert.Contains("max-age=2592000", cookies[1]);
        Assert.Contains("httponly", cookies[1]);
    }

    [Theory]
    [InlineData("91", "12")]
    [InlineData("43.1", "")]
    [InlineData("quarantatré", "12")]
    public async Task AnInvalidPosition_IsIgnored(string lat, string lon)
    {
        HttpResponseMessage response = await PostPreferencesAsync(("lat", lat), ("lon", lon), ("ritorno", "/"));

        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task TheNearMeOption_SentAsACity_ChangesNothing()
    {
        // Without the script the form of the header can send the option itself: it is not a city.
        HttpResponseMessage response = await PostPreferencesAsync(("citta", "__vicino"), ("ritorno", "/"));

        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task AnUnknownValue_IsIgnored()
    {
        HttpResponseMessage response = await PostPreferencesAsync(("lingua", "fr"), ("tema", "blue"), ("ritorno", "/"));

        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    private async Task<HttpResponseMessage> PostPreferencesAsync(params (string Name, string Value)[] fields)
    {
        using FormUrlEncodedContent form = new(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        return await Site.Client.PostAsync("/preferenze", form);
    }

    // The entries of a menu marked as the current page.
    [GeneratedRegex("<a href=\"[^\"]*\" aria-current=\"page\">([^<]+)</a>")]
    private static partial Regex CurrentMenuEntries();
}
