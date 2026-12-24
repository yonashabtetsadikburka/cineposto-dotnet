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
    [InlineData("/film/nebbia-sul-lago", "film", "Film")]
    [InlineData("/cinema/umbria/perugia", "cinemas", "Cinema")]
    [InlineData("/cinema/uci-perugia", "cinema", "Cinema")]
    [InlineData("/cerca?q=nebbia", "search", null)]
    [InlineData("/come-funziona", "info", null)]
    public async Task EveryAddress_IsAPageOfItsOwn(string path, string page, string? currentMenuEntry)
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains($"data-page=\"{page}\"", body);
        Assert.Contains("<html lang=\"it\" data-theme=\"dark\">", body);
        // The header, and the menu of phones.
        foreach (string name in new[] { "site-nav", "menu-nav" })
        {
            string menu = body[body.IndexOf($"<nav class=\"{name}\"", StringComparison.Ordinal)..];
            menu = menu[..menu.IndexOf("</nav>", StringComparison.Ordinal)];
            string[] current = [.. CurrentMenuEntries().Matches(menu).Select(m => m.Groups[1].Value)];
            Assert.Equal(currentMenuEntry is null ? [] : [currentMenuEntry], current);
            Assert.Contains("<a href=\"/film\"", menu);
        }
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
        Assert.Matches("<script src=\"/v/[0-9a-f]{12}/vendor/leaflet/leaflet\\.js\">", map);
        // It is served by the app, not by someone else.
        Assert.DoesNotContain("unpkg", map);
    }

    [Fact]
    public async Task AFilm_HasItsTitleInTheHeadAndItsSlugForTheScript()
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync($"/film/{TestSite.KnownFilm}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("<title>Nebbia sul Lago - CinePosto</title>", body);
        Assert.Contains($"data-slug=\"{TestSite.KnownFilm}\"", body);
        // The text of the Api is written escaped.
        Assert.Contains("content=\"Una trama &lt;inventata&gt; per i test.\"", body);
    }

    [Theory]
    [InlineData("/come-funziona", "Come funziona")]
    [InlineData("/segnala-un-errore", "Segnala un errore")]
    [InlineData("/informazioni-sui-dati", "Informazioni sui dati")]
    [InlineData("/privacy-e-cookie", "Privacy e cookie")]
    public async Task ThePagesOfTheFooter_AreDrawnOnTheServer_AndMarkedInTheFooter(string path, string title)
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains($"<title>{title} - CinePosto</title>", body);
        Assert.Contains($"<h1 class=\"page-title\">{title}</h1>", body);
        Assert.Contains($"<a href=\"{path}\" aria-current=\"page\">{title}</a>", body);
        Assert.Contains("data-page=\"info\"", body);
    }

    [Fact]
    public async Task TheSourcesPage_SaysWhichCinemasHaveFactsOnly_AndOffersRemoval()
    {
        (_, string body, _) = await Site.GetAsync("/informazioni-sui-dati");

        Assert.Contains("<p>Per The Space Corciano, The Space Terni, UCI Cinemas Perugia e il Cinema Don Bosco", body);
        Assert.Contains("Trame e locandine di questi cinema non vengono pubblicate.</p>", body);
        Assert.Contains("non vuoi che i tuoi orari compaiano qui, scrivici: li togliamo.</p>", body);
    }

    [Fact]
    public async Task EveryPage_LinksThePagesOfTheFooter()
    {
        (_, string body, _) = await Site.GetAsync("/");

        Assert.Contains("<nav class=\"footer-links\" aria-label=\"Informazioni sul sito\">", body);
        foreach (string path in new[] { "/come-funziona", "/segnala-un-errore", "/informazioni-sui-dati", "/privacy-e-cookie" })
        {
            Assert.Contains($"<a href=\"{path}\">", body);
        }
    }

    [Fact]
    public async Task OnlyTheImagesOfTheFirstSlide_ComeFirst()
    {
        (_, string body, _) = await Site.GetAsync("/");

        MatchCollection first = Regex.Matches(body, "<img[^>]*fetchpriority=\"high\"[^>]*>");
        int secondSlide = body.IndexOf("data-slide-index=\"1\"", StringComparison.Ordinal);

        Assert.NotEmpty(first);
        Assert.All(first, image => Assert.Contains("loading=\"eager\"", image.Value, StringComparison.Ordinal));
        Assert.True(secondSlide < 0 || first[^1].Index < secondSlide);
    }

    [Fact]
    public async Task ThePrivacyPage_ListsEveryCookieOfTheSite_AndTheMap()
    {
        (_, string body, _) = await Site.GetAsync("/privacy-e-cookie");

        foreach (string cookie in new[] { Preferences.SitePreferences.LanguageCookie, Preferences.SitePreferences.ThemeCookie, Preferences.SitePreferences.CityCookie, Preferences.SitePreferences.FollowCookie })
        {
            Assert.Contains($"<code>{cookie}</code>", body);
        }

        Assert.DoesNotContain("<code>cp_pos</code>", body);
        Assert.Contains("il tuo indirizzo IP arriva ai loro server", body);
    }

    [Fact]
    public async Task TheReportPage_SaysWhatToReport_InEnglishToo()
    {
        (_, string body, _) = await Site.GetAsync("/segnala-un-errore", "cp_lang=en");

        Assert.Contains("<h1 class=\"page-title\">Report an error</h1>", body);
        Assert.Contains("The day and time of the showing.", body);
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
        Assert.Contains("<title>UCI Cinemas Perugia - CinePosto</title>", body);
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
        HttpResponseMessage response = await PostPreferencesAsync(("lingua", "en"), ("tema", "light"), ("citta", "Città di Castello"), ("raggio", "15"), ("ritorno", "/film?x=1"));

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal("/film?x=1", response.Headers.Location?.OriginalString);
        string cookies = string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
        Assert.All(response.Headers.GetValues("Set-Cookie"), c => Assert.Contains("samesite=lax", c, StringComparison.OrdinalIgnoreCase));

        (_, string body, _) = await Site.GetAsync("/film", cookies);
        Assert.Contains("<html lang=\"en\" data-theme=\"light\">", body);
        Assert.Contains("<title>Films showing - CinePosto</title>", body);
        Assert.Contains("<option value=\"Città di Castello\" selected=\"selected\">Città di Castello</option>", body);
        Assert.Contains("name=\"raggio\" value=\"15\" checked=\"checked\" />", body);
        Assert.Contains("aria-label=\"Change location, now Città di Castello, within 15 km\"", body);
    }

    [Fact]
    public async Task TheLocation_IsAPanelWithThePositionFirst_ThenTheCityAndTheDistance()
    {
        (_, string body, _) = await Site.GetAsync("/film?genere=Giallo");
        string panel = body[body.IndexOf("id=\"areaPanel\"", StringComparison.Ordinal)..body.IndexOf("<form class=\"pref-form", StringComparison.Ordinal)];

        Assert.Contains("id=\"areaButton\" popovertarget=\"areaPanel\" aria-expanded=\"false\" aria-controls=\"areaPanel\" aria-label=\"Cambia località, ora Perugia, entro 30 km\">", body);
        int position = panel.IndexOf("Usa la mia posizione", StringComparison.Ordinal);
        int city = panel.IndexOf("id=\"citySelect\"", StringComparison.Ordinal);
        Assert.True(position >= 0 && position < city);
        Assert.Equal(["15", "30", "50", "tutta"], RadiusValues().Matches(panel).Select(m => m.Groups[1].Value));
        Assert.Contains("value=\"30\" checked=\"checked\" />", panel);
        // The filters of the page are kept when the area changes.
        Assert.Contains("<input type=\"hidden\" name=\"ritorno\" value=\"/film?genere=Giallo\" />", panel);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/film")]
    [InlineData("/film/nebbia-sul-lago")]
    [InlineData("/cinema")]
    public async Task EveryPage_ReadsTheSameArea_AndSaysWhichOneItIs(string path)
    {
        // Cinema Castello is 42 km from Perugia: only an area of 50 km, or the whole region, has it.
        (_, string near, _) = await Site.GetAsync(path, "cp_city=Perugia");
        (_, string wide, _) = await Site.GetAsync(path, "cp_city=Perugia; cp_radius=50");
        (_, string region, _) = await Site.GetAsync(path, "cp_city=Perugia; cp_radius=tutta");
        near = MainOf(near);
        wide = MainOf(wide);
        region = MainOf(region);

        Assert.DoesNotContain("Cinema Castello", near);
        Assert.Contains("Cinema Castello", wide);
        Assert.Contains("Cinema Castello", region);
        Assert.Contains("Perugia", near);
        Assert.Contains("tutta l’Umbria", region);
    }

    [Theory]
    [InlineData("/film?citta=Citt%C3%A0+di+Castello")]
    [InlineData("/cinema?raggio=50")]
    public async Task AnAreaInTheAddress_IsIgnored(string path)
    {
        (_, string body, _) = await Site.GetAsync(path);

        Assert.DoesNotContain("Cinema Castello", MainOf(body));
    }

    [Theory]
    [InlineData("tutta", "cp_radius=tutta;")]
    [InlineData("50", "cp_radius=50;")]
    [InlineData("31", null)]
    [InlineData("0", null)]
    [InlineData("", null)]
    public async Task TheRadius_IsSaved_WhenItIsOneOfThoseOffered(string radius, string? expected)
    {
        HttpResponseMessage response = await PostPreferencesAsync(("raggio", radius), ("ritorno", "/cinema?catena=uci"));

        Assert.Equal("/cinema?catena=uci", response.Headers.Location?.OriginalString);
        if (expected is null)
        {
            Assert.False(response.Headers.Contains("Set-Cookie"));
        }
        else
        {
            string cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
            Assert.StartsWith(expected, cookie);
            Assert.Contains("httponly", cookie);
        }
    }

    [Fact]
    public async Task NearMe_LeavesTheWholeRegion_AndKeepsADistance()
    {
        HttpResponseMessage region = await PostWithCookieAsync("cp_radius=tutta", ("lat", "43.11"), ("lon", "12.39"), ("ritorno", "/"));
        Assert.Contains(region.Headers.GetValues("Set-Cookie"), c => c.StartsWith("cp_radius=;", StringComparison.Ordinal));

        HttpResponseMessage fifty = await PostWithCookieAsync("cp_radius=50", ("lat", "43.11"), ("lon", "12.39"), ("ritorno", "/"));
        Assert.StartsWith("cp_city=Perugia;", Assert.Single(fifty.Headers.GetValues("Set-Cookie")));
    }

    [Fact]
    public async Task TheWholeRegion_IsAChoiceToo_WithoutInvitation()
    {
        (_, string body, _) = await Site.GetAsync("/", "cp_radius=tutta");

        Assert.Contains("<span class=\"city-name\">Umbria</span>", body);
        Assert.Contains("aria-label=\"Cambia località, ora Tutta l’Umbria\"", body);
        Assert.DoesNotContain("id=\"zoneInvite\"", body);
    }

    [Fact]
    public async Task UseMyPosition_IsOnlyInTheLocationPanel()
    {
        (_, string list, _) = await Site.GetAsync("/cinema");
        (_, string map, _) = await Site.GetAsync("/cinema?vista=mappa");

        Assert.DoesNotContain("Usa la mia posizione", MainOf(list));
        Assert.DoesNotContain("Vicino a me", list);
        Assert.DoesNotContain("Usa la mia posizione", MainOf(map));
        // The crosshair of the map stays.
        Assert.Contains("data-locate aria-label=\"Vai alla mia posizione\"", map);
    }

    private static string MainOf(string body) =>
        body[body.IndexOf("<main", StringComparison.Ordinal)..body.IndexOf("</main>", StringComparison.Ordinal)];

    [Fact]
    public async Task ACityWithoutCinemas_GivesTheDefaultCity_AndTheInvitation()
    {
        (_, string body, _) = await Site.GetAsync("/", "cp_city=Gubbio");

        // The largest city of Umbria, which has a cinema.
        Assert.Contains("<span class=\"city-name\">Perugia</span>", body);
        Assert.Contains("<option value=\"Perugia\" selected=\"selected\">Perugia</option>", body);
        Assert.DoesNotContain("<option value=\"\"", body);
        Assert.Contains("id=\"zoneInvite\"", body);
    }

    [Fact]
    public async Task AChosenCity_HasNoInvitation()
    {
        (_, string body, _) = await Site.GetAsync("/", "cp_city=Citt%C3%A0%20di%20Castello");

        Assert.Contains("<span class=\"city-name\">Città di Castello</span>", body);
        Assert.DoesNotContain("id=\"zoneInvite\"", body);
    }

    [Fact]
    public async Task TheTextBeforeThePosition_IsInThePage()
    {
        (_, string body, _) = await Site.GetAsync("/");

        Assert.Contains("<div class=\"near-consent\" id=\"nearConsent\" hidden>", body);
        Assert.Contains("Usiamo la tua posizione solo per mostrarti i cinema più vicini.", body);
    }

    [Fact]
    public async Task AnEmptyCity_DeletesTheCookie()
    {
        HttpResponseMessage response = await PostPreferencesAsync(("citta", ""), ("ritorno", "/"));

        string cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("cp_city=;", cookie);
        Assert.Contains("expires=Thu, 01 Jan 1970", cookie);
    }

    [Fact]
    public async Task ThePositionOfOlderVersions_IsDeleted_AndNotUsed()
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/preferenze")
        {
            Content = new FormUrlEncodedContent([new("tema", "light"), new("ritorno", "/")]),
        };
        request.Headers.Add("Cookie", "cp_pos=43.46%2C12.24");
        HttpResponseMessage response = await Site.Client.SendAsync(request);

        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("cp_pos=;", StringComparison.Ordinal) && c.Contains("expires=Thu, 01 Jan 1970"));

        // A page read with it measures from the default city, not from the old position (at Cinema Castello).
        (_, string body, _) = await Site.GetAsync("/", "cp_pos=43.46%2C12.24");
        Assert.Contains("<span class=\"city-name\">Perugia</span>", body);
        Assert.Contains("<p class=\"film-cinema-sub\">Perugia, nella tua città</p>", body);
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
    public async Task NearMe_KeepsOnlyTheNearestCity()
    {
        // Near UCI Perugia (43.1, 12.36), far from Cinema Castello (43.46, 12.24).
        HttpResponseMessage response = await PostPreferencesAsync(("lat", "43.11074"), ("lon", "12.38823"), ("ritorno", "/"));

        string cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("cp_city=Perugia;", cookie);
        Assert.Contains("httponly", cookie);
        Assert.DoesNotContain("43.11", cookie);
    }

    [Fact]
    public async Task NearMe_FarFromEveryCinema_StillGivesTheNearestCity()
    {
        HttpResponseMessage response = await PostPreferencesAsync(("lat", "45.46"), ("lon", "9.19"), ("ritorno", "/"));

        Assert.StartsWith("cp_city=Citt%C3%A0%20di%20Castello;", Assert.Single(response.Headers.GetValues("Set-Cookie")));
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
    public async Task Following_AddsTheCinema_AfterTheOthers_AndGoesBackToTheCards()
    {
        HttpResponseMessage response = await PostWithCookieAsync("cp_follow=uci-perugia", ("segui", "cinema-castello"), ("ritorno", "/#cinema-vicini"));

        Assert.Equal("/#cinema-vicini", response.Headers.Location?.OriginalString);
        string cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("cp_follow=uci-perugia.cinema-castello;", cookie);
        Assert.Contains("max-age=31536000", cookie);
        Assert.Contains("httponly", cookie);
    }

    [Fact]
    public async Task Unfollowing_RemovesTheCinema_AndTheLastOneDeletesTheCookie()
    {
        HttpResponseMessage one = await PostWithCookieAsync("cp_follow=uci-perugia.cinema-castello", ("nonseguire", "uci-perugia"), ("ritorno", "/"));
        Assert.StartsWith("cp_follow=cinema-castello;", Assert.Single(one.Headers.GetValues("Set-Cookie")));

        HttpResponseMessage last = await PostWithCookieAsync("cp_follow=uci-perugia", ("nonseguire", "uci-perugia"), ("ritorno", "/"));
        string cookie = Assert.Single(last.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("cp_follow=;", cookie);
        Assert.Contains("expires=Thu, 01 Jan 1970", cookie);
    }

    [Theory]
    [InlineData("UCI")]
    [InlineData("uci perugia")]
    [InlineData("-uci")]
    [InlineData("a--b")]
    [InlineData("uci.perugia")]
    public async Task FollowingSomethingThatIsNotASlug_ChangesNothing(string slug)
    {
        HttpResponseMessage response = await PostPreferencesAsync(("segui", slug), ("ritorno", "/"));

        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public void TheCookieOfTheFollowed_KeepsOnlySlugs_OnceEach_InOrder()
    {
        Assert.Equal(["b", "a-1"], Preferences.SitePreferences.ParseFollowed("b.A.a-1..b.-x"));
        Assert.Equal(Preferences.SitePreferences.MaxFollowed, Preferences.SitePreferences.ParseFollowed(string.Join('.', Enumerable.Range(1, 60).Select(i => $"c{i}"))).Count);
    }

    [Fact]
    public async Task ThemeAndLanguage_AreInTheHeaderAndInTheMenu_WithTheChosenOnesPressed()
    {
        (_, string body, _) = await Site.GetAsync("/film", "cp_theme=light; cp_lang=en");

        Assert.Contains("popovertarget=\"prefsPanel\" aria-expanded=\"false\" aria-controls=\"prefsPanel\" aria-label=\"Preferences: theme and language\"", body);
        string panel = body[body.IndexOf("id=\"prefsPanel\"", StringComparison.Ordinal)..body.IndexOf("id=\"menuToggle\"", StringComparison.Ordinal)];
        string menu = body[body.IndexOf("class=\"menu-prefs\"", StringComparison.Ordinal)..body.IndexOf("</header>", StringComparison.Ordinal)];
        string[] expected = ["tema=auto:false:Auto", "tema=light:true:Light", "tema=dark:false:Dark", "lingua=it:false:Italiano", "lingua=en:true:English"];
        Assert.Equal(expected, Choices(panel));
        Assert.Equal(expected, Choices(menu));
        Assert.Contains("<input type=\"hidden\" name=\"ritorno\" value=\"/film\" />", panel);

        static IEnumerable<string> Choices(string part) =>
            Segments().Matches(part).Select(m => $"{m.Groups[1].Value}={m.Groups[2].Value}:{m.Groups[3].Value}:{m.Groups[4].Value}");
    }

    [Theory]
    [InlineData(null, "en", "Today")]
    [InlineData("cp_lang=it", "it", "Oggi")]
    [InlineData("cp_lang=fr", "en", "Today")]
    public async Task AtTheFirstVisit_TheLanguageIsTheOneOfTheBrowser_AndAChoiceWins(string? cookie, string language, string home)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/film");
        request.Headers.Add("Accept-Language", "en-GB,en;q=0.9,it;q=0.5");
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        HttpResponseMessage response = await Site.Client.SendAsync(request);
        string body = await response.Content.ReadAsStringAsync();

        Assert.Contains($"<html lang=\"{language}\"", body);
        Assert.Contains($">{home}</a>", body);
        // The addresses are the same in every language, and nothing is stored until the visitor chooses.
        Assert.Contains("<a href=\"/cinema\">", body);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal(["Accept-Language", "Cookie"], response.Headers.Vary);
    }

    [Theory]
    [InlineData("cp_lang=it", "Locandine e schede dei film da TMDB. Questo sito usa le API di TMDB ma non &#xE8; approvato n&#xE9; certificato da TMDB. <span class=\"footer-updated\">Orari aggiornati oggi alle 03:00 dai siti dei cinema.</span>")]
    [InlineData("cp_lang=en", "Film posters and details from TMDB. This application uses TMDB and the TMDB APIs but is not endorsed, certified, or otherwise approved by TMDB. <span class=\"footer-updated\">Hours updated today at 03:00 from the cinemas&#x27; websites.</span>")]
    public async Task TheNoticeOfTmdb_IsInTheLanguageOfThePage(string cookie, string expected)
    {
        foreach (string path in new[] { "/", "/film", "/cinema", "/film/nebbia-sul-lago", "/cinema/uci-perugia", "/cerca", "/privacy-e-cookie" })
        {
            (_, string body, _) = await Site.GetAsync(path, cookie);
            string footer = body[body.IndexOf("<footer", StringComparison.Ordinal)..];

            Assert.Matches("src=\"/v/[0-9a-f]{12}/assets/tmdb\\.svg\" alt=\"TMDB\"", footer);
            Assert.Contains(WebUtility.HtmlDecode(expected), WebUtility.HtmlDecode(footer));
        }
    }

    [Fact]
    public async Task TheDates_AreWrittenAsInTheLanguageOfThePage()
    {
        (_, string italian, _) = await Site.GetAsync("/film", "cp_lang=it");
        (_, string english, _) = await Site.GetAsync("/film", "cp_lang=en");

        Assert.Contains("<h1 class=\"films-heading\">Film in sala oggi, martedì 22 settembre</h1>", italian);
        Assert.Contains("<h1 class=\"films-heading\">Films showing today, Tuesday, 22 September</h1>", english);
        Assert.Contains("href=\"/film?giorno=2026-09-23\" aria-label=\"Wednesday, 23 September\"", english);
    }

    [Fact]
    public async Task TheThemeOfTheDevice_CanBeChosen()
    {
        HttpResponseMessage response = await PostPreferencesAsync(("tema", "auto"), ("ritorno", "/"));
        string cookie = Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';')[0];
        Assert.Equal("cp_theme=auto", cookie);

        (_, string body, _) = await Site.GetAsync("/", cookie);
        Assert.Contains("<html lang=\"it\" data-theme=\"auto\">", body);
        Assert.Contains($"<meta name=\"theme-color\" media=\"(prefers-color-scheme: light)\" content=\"{SiteManifest.PageColor("light")}\" />", body);
        Assert.Contains($"<meta name=\"theme-color\" media=\"(prefers-color-scheme: dark)\" content=\"{SiteManifest.PageColor("dark")}\" />", body);
    }

    [Theory]
    [InlineData("/film/nebbia-sul-lago", "/ > /film > Nebbia sul Lago")]
    [InlineData("/cinema/umbria/perugia/perugia", "/cinema?raggio=tutti > /cinema/umbria > /cinema/umbria/perugia > Perugia")]
    [InlineData("/cinema/uci-perugia", "/cinema > /cinema/umbria > /cinema/umbria/perugia/perugia > UCI Cinemas Perugia")]
    public async Task TheBreadcrumbs_EndWithThePage_AndTheirArrowsAreNotRead(string path, string expected)
    {
        (_, string body, _) = await Site.GetAsync(path);
        string crumbs = body[body.IndexOf("<nav class=\"crumbs\"", StringComparison.Ordinal)..];
        crumbs = crumbs[..crumbs.IndexOf("</nav>", StringComparison.Ordinal)];

        string[] steps = expected.Split(" > ");
        Assert.Equal(steps, CrumbSteps().Matches(crumbs).Select(m => m.Groups[1].Value + m.Groups[2].Value));
        Assert.Equal(steps.Length - 1, crumbs.Split("<svg class=\"icon crumb-arrow\"").Length - 1);
        Assert.Equal(steps.Length - 1, crumbs.Split("aria-hidden=\"true\"").Length - 1);
        Assert.Contains($"<span aria-current=\"page\">{steps[^1]}</span>", crumbs);
        Assert.DoesNotContain(">/<", crumbs);
    }

    [Fact]
    public async Task AnUnknownValue_IsIgnored()
    {
        HttpResponseMessage response = await PostPreferencesAsync(("lingua", "fr"), ("tema", "blue"), ("ritorno", "/"));

        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    private async Task<HttpResponseMessage> PostWithCookieAsync(string cookie, params (string Name, string Value)[] fields)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/preferenze")
        {
            Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value))),
        };
        request.Headers.Add("Cookie", cookie);
        return await Site.Client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> PostPreferencesAsync(params (string Name, string Value)[] fields)
    {
        using FormUrlEncodedContent form = new(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        return await Site.Client.PostAsync("/preferenze", form);
    }

    [GeneratedRegex("<button type=\"submit\" name=\"(tema|lingua)\" value=\"([a-z]+)\" aria-pressed=\"(true|false)\"(?: lang=\"[a-z]+\")?>([^<]+)</button>")]
    private static partial Regex Segments();

    [GeneratedRegex("<a href=\"([^\"]+)\">|<span aria-current=\"page\">([^<]+)</span>")]
    private static partial Regex CrumbSteps();

    [GeneratedRegex("name=\"raggio\" value=\"([^\"]+)\"")]
    private static partial Regex RadiusValues();

    // The entries of a menu marked as the current page.
    [GeneratedRegex("<a href=\"[^\"]*\" aria-current=\"page\">([^<]+)</a>")]
    private static partial Regex CurrentMenuEntries();
}
