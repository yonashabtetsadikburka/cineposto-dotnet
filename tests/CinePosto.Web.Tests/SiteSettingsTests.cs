using System.Net;

namespace CinePosto.Web.Tests;

/// <summary>Sites started with other settings, or without an Api to read.</summary>
public sealed class SiteSettingsTests
{
    [Fact]
    public async Task WithoutTheApi_APageThatNeedsItIsUnavailable_TheOthersStillDraw()
    {
        await using TestSite site = await TestSite.StartAsync(apiDown: true);

        (HttpStatusCode filmStatus, string filmBody, _) = await site.GetAsync($"/film/{TestSite.KnownFilm}");
        (HttpStatusCode cinemaStatus, _, _) = await site.GetAsync("/cinema/uci-perugia");
        (HttpStatusCode homeStatus, string homeBody, _) = await site.GetAsync("/");
        (HttpStatusCode listStatus, string listBody, _) = await site.GetAsync("/film");
        (HttpStatusCode searchStatus, _, _) = await site.GetAsync("/cerca?q=nebbia");
        (HttpStatusCode infoStatus, string infoBody, _) = await site.GetAsync("/privacy-e-cookie");
        (HttpStatusCode proxyStatus, string proxyBody, _) = await site.GetAsync("/api/v1/films");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, filmStatus);
        Assert.Contains("Programmazione non disponibile", filmBody);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, cinemaStatus);
        // Every page with showtimes is drawn here and needs the data; a page of information does not.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, homeStatus);
        Assert.Contains("Programmazione non disponibile", homeBody);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, listStatus);
        Assert.Contains("Programmazione non disponibile", listBody);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, searchStatus);
        Assert.Equal(HttpStatusCode.OK, infoStatus);
        // Without the cities the header names the region, the only choice it has.
        Assert.Contains("<span class=\"city-name\">Umbria</span>", infoBody);
        Assert.DoesNotContain("id=\"areaPanel\"", infoBody);
        Assert.Equal(HttpStatusCode.BadGateway, proxyStatus);
        Assert.Equal("{\"code\":\"api_unavailable\"}", proxyBody);
    }

    [Fact]
    public async Task WithIndexingAllowed_AFoundPageHasACanonicalLink_ANotFoundOneHasNone()
    {
        await using TestSite site = await TestSite.StartAsync(settings: new Dictionary<string, string?>
        {
            ["CINEPOSTO_ALLOW_INDEXING"] = "true",
            ["CINEPOSTO_PUBLIC_BASE_URL"] = "https://cineposto.example/",
        });

        (_, string film, HttpResponseMessage response) = await site.GetAsync($"/film/{TestSite.KnownFilm}?utm=x");
        (_, string map, _) = await site.GetAsync("/cinema?vista=mappa&x=1");
        (_, string missing, _) = await site.GetAsync("/film/non-esiste");

        Assert.DoesNotContain("noindex", film);
        Assert.False(response.Headers.Contains("X-Robots-Tag"));
        Assert.Contains($"<link rel=\"canonical\" href=\"https://cineposto.example/film/{TestSite.KnownFilm}\" />", film);
        Assert.Contains("<link rel=\"canonical\" href=\"https://cineposto.example/cinema?vista=mappa\" />", map);
        Assert.DoesNotContain("rel=\"canonical\"", missing);
        Assert.Contains("<meta name=\"robots\" content=\"noindex\" />", missing);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not an address")]
    [InlineData("ftp://api:8080")]
    public void WithoutAValidApiAddress_TheSiteRefusesToStart(string? apiUrl)
    {
        Dictionary<string, string?> settings = new() { ["CINEPOSTO_API_BASE_URL"] = apiUrl, ["WEB_ROOT"] = TestSite.WebRoot() };

        Assert.Null(WebApp.Create([], settings, out string? error));
        Assert.Contains("CINEPOSTO_API_BASE_URL", error);
    }

    [Theory]
    [InlineData(null, WebSettings.DefaultMapTileUrl)]
    [InlineData(" ", WebSettings.DefaultMapTileUrl)]
    [InlineData("https://tiles.example/osm/{z}/{x}/{y}.png?key=a", "https://tiles.example/osm/{z}/{x}/{y}.png?key=a")]
    public async Task TheImagesOfTheMap_ComeFromTheSetting(string? setting, string expected)
    {
        await using TestSite site = await TestSite.StartAsync(settings: new Dictionary<string, string?> { [WebSettings.MapTileUrlKey] = setting });

        (_, string map, _) = await site.GetAsync("/cinema?vista=mappa");

        Assert.Contains($"data-tiles=\"{expected}\"", map);
    }

    [Theory]
    [InlineData("https://tiles.example/{z}/{x}.png")]
    [InlineData("file:///tiles/{z}/{x}/{y}.png")]
    [InlineData("/tiles/{z}/{x}/{y}.png")]
    public void AWrongAddressOfTheMapImages_RefusesToStart(string tiles)
    {
        Dictionary<string, string?> settings = new()
        {
            [WebSettings.ApiBaseUrlKey] = "http://127.0.0.1:9",
            [WebSettings.MapTileUrlKey] = tiles,
            ["WEB_ROOT"] = TestSite.WebRoot(),
        };

        Assert.Null(WebApp.Create([], settings, out string? error));
        Assert.Contains(WebSettings.MapTileUrlKey, error);
    }

    [Fact]
    public void WithoutTheTexts_TheSiteRefusesToStart()
    {
        Dictionary<string, string?> settings = new()
        {
            ["CINEPOSTO_API_BASE_URL"] = "http://127.0.0.1:9",
            ["WEB_ROOT"] = Path.Combine(Path.GetTempPath(), "cineposto-no-web-root"),
        };

        Assert.Null(WebApp.Create([], settings, out string? error));
        Assert.Contains("i18n/it.json", error);
    }
}
