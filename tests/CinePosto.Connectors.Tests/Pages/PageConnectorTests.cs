using System.Globalization;
using System.Net;
using System.Text.Json;
using CinePosto.Connectors.AstraGubbio;
using CinePosto.Connectors.AstraSanGiustino;
using CinePosto.Connectors.DonBosco;
using CinePosto.Connectors.EdLewis;
using CinePosto.Connectors.Metropolis;
using CinePosto.Connectors.Monicelli;
using CinePosto.Connectors.MultisalaCorso;
using CinePosto.Connectors.Pegasus;
using CinePosto.Connectors.PoliteamaLucioli;
using CinePosto.Connectors.PostModernissimo;
using CinePosto.Connectors.SalaFrau;
using CinePosto.Connectors.SchemaOrg;
using CinePosto.Domain.Models;

namespace CinePosto.Connectors.Tests.Pages;

/// <summary>
/// The connectors that read the pages of a cinema website. The pages of <c>Golden/pages</c> are invented. The expected
/// values come from the connectors of the Python project, run on the same pages with the title and duration normalizers of
/// the Domain (those of the legacy project, with the rules about numbers in titles changed).
/// </summary>
public sealed class PageConnectorTests
{
    private const string GoldenRoot = "Golden/pages";

    /// <summary>Every cinema read from its pages, with the page its showings point to when they have no link.</summary>
    private static readonly Dictionary<string, (Func<HttpClient, ICinemaConnector> Create, string ProgrammeUrl)> Cinemas = new(
        SchemaOrgOptions.All.Select(options => KeyValuePair.Create<string, (Func<HttpClient, ICinemaConnector>, string)>(
            options.CinemaSlug, (http => new SchemaOrgConnector(http, options with { RequestDelay = TimeSpan.Zero }), options.ProgrammeUrl))))
    {
        ["cinema-metropolis"] = (http => new MetropolisConnector(http, requestDelay: TimeSpan.Zero), "https://www.cinemametropolis.it/"),
        ["cinema-astra-gubbio"] = (http => new AstraGubbioConnector(http), "https://www.cinemaastra.com/"),
        ["cinema-sala-frau"] = (http => new SalaFrauConnector(http, requestDelay: TimeSpan.Zero), "https://cinemasalafrau.it/category/in-programmazione/"),
        ["postmodernissimo"] = (http => new PostModernissimoConnector(http, requestDelay: TimeSpan.Zero), "https://www.postmodernissimo.com/"),
        ["politeama-lucioli"] = (http => new PoliteamaLucioliConnector(http, requestDelay: TimeSpan.Zero), "https://www.cinemapoliteamaterni.it/index.php"),
        ["cinema-monicelli"] = (http => new MonicelliConnector(http, requestDelay: TimeSpan.Zero), "https://www.cinemanarni.com/"),
        ["cinema-sala-pegasus"] = (http => new PegasusConnector(http, requestDelay: TimeSpan.Zero), "https://cinemasalapegasus.it/"),
        ["multisala-corso"] = (http => new MultisalaCorsoConnector(http, requestDelay: TimeSpan.Zero), "https://www.cinetusciavillage.it/mco"),
        ["cinema-ed-lewis"] = (http => new EdLewisConnector(http, requestDelay: TimeSpan.Zero), "https://comune.montone.pg.it/eventi"),
        ["cinema-teatro-astra-san-giustino"] = (http => new AstraSanGiustinoConnector(http, requestDelay: TimeSpan.Zero), "https://www.astrazioni.net/programmazione"),
        ["cinema-don-bosco"] = (http => new DonBoscoConnector(http, requestDelay: TimeSpan.Zero), "https://www.cinemap.it/gualdo-tadino/cinema/don-bosco-gualdo-tadino"),
    };

    public static TheoryData<string, string> GoldenCases()
    {
        TheoryData<string, string> data = [];
        foreach (string file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, GoldenRoot), "expected_*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileName(Path.GetDirectoryName(file))!, Path.GetFileNameWithoutExtension(file)["expected_".Length..]);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(GoldenCases))]
    public async Task ScrapeAsync_MatchesGoldenCase(string caseName, string slug)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, GoldenRoot, caseName);
        JsonElement parameters = ReadJson(Path.Combine(directory, "params.json"));
        JsonElement expected = ReadJson(Path.Combine(directory, $"expected_{slug}.json"));
        PageHandler handler = new(parameters.GetProperty("pages").EnumerateArray().ToDictionary(
            // A browser and HttpClient write a space of an address as %20.
            page => new Uri(page.GetProperty("url").GetString()!).AbsoluteUri,
            page => ((HttpStatusCode)page.GetProperty("status").GetInt32(), File.ReadAllText(Path.Combine(directory, page.GetProperty("body").GetString()!)))));

        ScrapeResult actual = await ScrapeAsync(handler, slug, DateOf(parameters.GetProperty("today")), [.. parameters.GetProperty("dates").EnumerateArray().Select(DateOf)]);

        Assert.Equal(expected.GetProperty("error_phases").EnumerateArray().Select(e => e.GetString()), actual.Errors.Select(e => e.Phase));
        JsonElement[] films = [.. expected.GetProperty("films").EnumerateArray()];
        Assert.Equal(films.Select(f => f.GetProperty("title").GetString()), actual.Films.Select(f => f.Title));
        foreach ((JsonElement film, ScrapedFilm found) in films.Zip(actual.Films))
        {
            Assert.Equal(film.GetProperty("title_normalized").GetString(), found.TitleNormalized);
            Assert.Equal(film.GetProperty("poster").GetString(), found.Poster);
            Assert.Equal(film.GetProperty("description").GetString(), found.Description);
            Assert.Equal(film.GetProperty("director").GetString(), found.Director);
            Assert.Equal(film.GetProperty("genres").EnumerateArray().Select(g => g.GetString()), found.Genres);
            Assert.Equal(film.GetProperty("duration").GetString(), found.DurationMinutes is { } minutes ? $"{minutes} min" : null);
            Assert.Equal(
                film.GetProperty("showings").EnumerateArray().Select(s => (
                    s.GetProperty("date").GetString(),
                    string.Join(' ', s.GetProperty("times").EnumerateArray().Select(t => t.GetString())),
                    s.GetProperty("language").GetString(),
                    // Deviation: without its own link a showing points to the programme page.
                    s.GetProperty("source_url").GetString() ?? Cinemas[slug].ProgrammeUrl)),
                found.Showings.Select(s => (
                    (string?)s.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    string.Join(' ', s.Times.Select(t => t.ToString("HH:mm", CultureInfo.InvariantCulture))),
                    s.Language,
                    s.SourceUrl!)));
            Assert.All(found.Showings, s => Assert.Equal(slug, s.CinemaSlug));
        }
    }

    [Fact]
    public void EveryCinema_HasAnOrdinaryAnEmptyAndAMalformedCase()
    {
        string[] cases = [.. GoldenCases().Select(row => $"{row[0]}/{row[1]}")];

        Assert.All(Cinemas.Keys, slug => Assert.All(
            new[] { "window", "no_showings", "malformed", "http500" }, name => Assert.Contains($"{name}/{slug}", cases)));
    }

    [Fact]
    public async Task Metropolis_AsksTheHomePageAndEachFilmOnce_AndNothingElse()
    {
        PageHandler handler = new(new()
        {
            ["https://www.cinemametropolis.it/"] = (HttpStatusCode.OK, """
                <a href="/films/uno/">Uno</a><a href="/films/uno">Uno</a><a href="/films/uno/?da=menu">Uno</a><a href="/films/due/">Due</a>
                <a href="/films/">Elenco</a><a href="/films-sitemap.xml">Mappa</a><a href="https://evil.example.test/films/tre/">Tre</a>
                <a href="https://www.cinemametropolis.it:8443/films/quattro/">Quattro</a><a href="https://www.cinemametropolis.it@evil.example.test/films/cinque/">Cinque</a>
                """),
        });

        ScrapeResult result = await ScrapeAsync(handler, "cinema-metropolis", new DateOnly(2026, 9, 22), null);

        Assert.Equal(
            ["https://www.cinemametropolis.it/", "https://www.cinemametropolis.it/films/uno/", "https://www.cinemametropolis.it/films/due/"], handler.Asked);
        Assert.Equal(["detail", "detail"], result.Errors.Select(e => e.Phase));
        Assert.Equal("https://www.cinemametropolis.it/films/uno/", result.Errors[0].Url);
    }

    [Fact]
    public async Task SalaFrau_NeverAsksAnotherSite()
    {
        PageHandler handler = new(new()
        {
            ["https://cinemasalafrau.it/category/in-programmazione/"] = (HttpStatusCode.OK, """
                <article><h3 class="title"><a href="https://evil.example.test/uno/">Uno</a></h3></article>
                <article><h3 class="title"><a href="https://cinemasalafrau.it:8443/due/">Due</a></h3></article>
                <article><h3 class="title"><a href="javascript:alert(1)">Tre</a></h3></article>
                <article><h3 class="title"><a href="/quattro/">Quattro</a></h3></article>
                """),
        });

        await ScrapeAsync(handler, "cinema-sala-frau", new DateOnly(2026, 9, 22), null);

        Assert.Equal(["https://cinemasalafrau.it/category/in-programmazione/", "https://cinemasalafrau.it/quattro/"], handler.Asked);
    }

    [Fact]
    public async Task SalaFrau_DoesNotTakeTheTimesAsTheSynopsis()
    {
        PageHandler handler = new(new()
        {
            ["https://cinemasalafrau.it/category/in-programmazione/"] = (HttpStatusCode.OK, "<article><h3 class='title'><a href='/uno/'>Uno</a></h3></article>"),
            ["https://cinemasalafrau.it/uno/"] = (HttpStatusCode.OK, "<h1>Uno</h1><article><p>SABATO 26 SET ore 21.00</p><p>La trama.</p></article>"),
        });

        ScrapeResult result = await ScrapeAsync(handler, "cinema-sala-frau", new DateOnly(2026, 9, 22), null);

        Assert.Equal("La trama.", Assert.Single(result.Films).Description);
    }

    /// <summary>Deviation from the Python code, which would keep films without showings and no error.</summary>
    [Fact]
    public async Task PostModernissimo_WhenItsDataCannotBeRead_RecordsAnErrorAndNoFilm()
    {
        PageHandler handler = new(new()
        {
            ["https://www.postmodernissimo.com/"] = (HttpStatusCode.OK, "<ul class='movie-container'><li class='movie-item'><a href='/films/uno'><h2>Uno</h2></a></li></ul>"),
        });

        ScrapeResult result = await ScrapeAsync(handler, "postmodernissimo", new DateOnly(2026, 9, 22), null);

        Assert.Empty(result.Films);
        Assert.Equal("scrape", Assert.Single(result.Errors).Phase);
    }

    [Fact]
    public async Task PostModernissimo_WhenAFilmPageIsRefused_AsksNothingElse_AndKeepsTheHomePage()
    {
        PageHandler handler = new(new()
        {
            ["https://www.postmodernissimo.com/"] = (HttpStatusCode.OK, PostModernissimoHome("Oliver", "Due", "Cinema dal vivo")),
            ["https://www.postmodernissimo.com/films/0"] = (HttpStatusCode.Forbidden, string.Empty),
        });

        ScrapeResult result = await ScrapeAsync(handler, "postmodernissimo", new DateOnly(2026, 9, 22), null);

        Assert.Equal(["https://www.postmodernissimo.com/", "https://www.postmodernissimo.com/films/0"], handler.Asked);
        // "live" inside "Oliver" does not make it an event. The title with "dal vivo" is one.
        Assert.Equal(["Oliver", "Due"], result.Films.Select(f => f.Title));
        Assert.Equal("detail", Assert.Single(result.Errors).Phase);
    }

    [Theory]
    [InlineData("https://evil.example.test/films/0")]
    [InlineData("https://www.postmodernissimo.com:8443/films/0")]
    [InlineData("javascript:alert(1)")]
    public async Task PostModernissimo_NeverAsksAnotherSite(string permalink)
    {
        PageHandler handler = new(new()
        {
            ["https://www.postmodernissimo.com/"] = (HttpStatusCode.OK, PostModernissimoHome("Uno").Replace("https://www.postmodernissimo.com/films/0", permalink, StringComparison.Ordinal)),
        });

        ScrapeResult result = await ScrapeAsync(handler, "postmodernissimo", new DateOnly(2026, 9, 22), null);

        Assert.Equal(["https://www.postmodernissimo.com/"], handler.Asked);
        Assert.Single(result.Films);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public async Task PoliteamaLucioli_WhenAFilmPageIsRefused_AsksNothingElse_AndGivesNoFilm()
    {
        PageHandler handler = new(new()
        {
            ["https://www.cinemapoliteamaterni.it/index.php"] = (HttpStatusCode.OK, """
                <div class="movie"><a class="movie-title" href="./movie-detail.php?id=1">Uno</a></div>
                <div class="movie"><a class="movie-title" href="./movie-detail.php?id=2">Due</a></div>
                <div class="movie"><a class="movie-title" href="./movie-detail.php?id=3">Tre</a></div>
                """),
            ["https://www.cinemapoliteamaterni.it/movie-detail.php?id=1"] = (HttpStatusCode.OK, "<div class='turns_container'><span class='turn'>MAR 22/09/2026 21:00</span></div>"),
            ["https://www.cinemapoliteamaterni.it/movie-detail.php?id=2"] = (HttpStatusCode.TooManyRequests, string.Empty),
        });

        ScrapeResult result = await ScrapeAsync(handler, "politeama-lucioli", new DateOnly(2026, 9, 22), null);

        Assert.Equal(3, handler.Asked.Count);
        Assert.Empty(result.Films);
        Assert.Equal("detail", Assert.Single(result.Errors).Phase);
    }

    [Fact]
    public async Task DonBosco_AsksEachWeekOnce_AndGoesOnAfterADayWithoutShowings()
    {
        const string Cinema = "https://www.cinemap.it/gualdo-tadino/cinema/don-bosco-gualdo-tadino";
        static string Page(params string[] starts) => string.Concat(starts.Select(start =>
            $$"""<script type="application/ld+json">{"@type":"ScreeningEvent","name":"Nebbia sul Lago","startDate":"{{start}}"}</script>"""));
        PageHandler handler = new(new()
        {
            [Cinema] = (HttpStatusCode.OK, Page("2026-09-22T19:00:00Z")),
            // The week of 21-27 September has nothing on the 23rd, the 25th and the 27th.
            [$"{Cinema}?date=2026-09-23"] = (HttpStatusCode.OK, Page("2026-09-22T19:00:00Z", "2026-09-24T19:00:00Z", "2026-09-26T19:00:00Z")),
            [$"{Cinema}?date=2026-09-28"] = (HttpStatusCode.OK, Page("2026-09-28T19:00:00Z")),
        });

        ScrapeResult result = await ScrapeAsync(handler, "cinema-don-bosco", new DateOnly(2026, 9, 22), null);

        Assert.Equal([Cinema, $"{Cinema}?date=2026-09-23", $"{Cinema}?date=2026-09-28"], handler.Asked);
        Assert.Empty(result.Errors);
        Assert.Equal(
            [new DateOnly(2026, 9, 22), new DateOnly(2026, 9, 24), new DateOnly(2026, 9, 26), new DateOnly(2026, 9, 28)],
            result.Films.Single().Showings.Select(s => s.Date).Order());
    }

    [Fact]
    public async Task DonBosco_WhenCineMapRefusesTheProgramme_AsksNothingElse_AndGivesNoFilm()
    {
        PageHandler handler = new(new()
        {
            ["https://www.cinemap.it/gualdo-tadino/cinema/don-bosco-gualdo-tadino"] = (HttpStatusCode.Forbidden, "Forbidden"),
        });

        ScrapeResult result = await ScrapeAsync(handler, "cinema-don-bosco", new DateOnly(2026, 9, 22), null);

        Assert.Single(handler.Asked);
        Assert.Empty(result.Films);
        Assert.Equal("scrape", Assert.Single(result.Errors).Phase);
    }

    [Fact]
    public async Task DonBosco_WhenCineMapRefusesAFilmPage_KeepsTheShowings_AndAsksNoOtherFilmPage()
    {
        // The events of a list are read from the last one, as in Python.
        string Event(string name, string url) =>
            $$$"""{"@type":"ScreeningEvent","name":"{{{name}}}","startDate":"2026-09-22T19:00:00Z","workPresented":{"@id":"{{{url}}}"}}""";
        PageHandler handler = new(new()
        {
            ["https://www.cinemap.it/gualdo-tadino/cinema/don-bosco-gualdo-tadino"] = (HttpStatusCode.OK,
                $"""<script type="application/ld+json">[{Event("Due", "https://www.cinemap.it/gualdo-tadino/film/due")},{Event("Uno", "https://www.cinemap.it/gualdo-tadino/film/uno")},{Event("Fuori", "https://evil.example.test/x")}]</script>"""),
            ["https://www.cinemap.it/gualdo-tadino/film/uno"] = (HttpStatusCode.TooManyRequests, string.Empty),
        });

        ScrapeResult result = await ScrapeAsync(handler, "cinema-don-bosco", new DateOnly(2026, 9, 22), [new DateOnly(2026, 9, 22)]);

        Assert.Equal(["https://www.cinemap.it/gualdo-tadino/cinema/don-bosco-gualdo-tadino", "https://www.cinemap.it/gualdo-tadino/film/uno"], handler.Asked);
        Assert.Equal(["Fuori", "Uno", "Due"], result.Films.Select(f => f.Title));
        Assert.Equal("detail", Assert.Single(result.Errors).Phase);
    }

    [Fact]
    public async Task EdLewis_WhenALaterPageIsRefused_AsksNothingElse_AndGivesNoFilm()
    {
        PageHandler handler = new(new()
        {
            ["https://comune.montone.pg.it/eventi"] = (HttpStatusCode.OK, Montone("https://comune.montone.pg.it/menu/1/carica")),
            ["https://comune.montone.pg.it/menu/1/carica?page=2"] = (HttpStatusCode.TooManyRequests, string.Empty),
        });

        ScrapeResult result = await ScrapeAsync(handler, "cinema-ed-lewis", new DateOnly(2026, 9, 22), null);

        Assert.Equal(2, handler.Asked.Count);
        Assert.Empty(result.Films);
        Assert.Equal("scrape", Assert.Single(result.Errors).Phase);
    }

    [Theory]
    [InlineData("Sala Cinema ED LEWIS proiezione del film: 𝐀 𝐂𝐡𝐫𝐢𝐬𝐭𝐦𝐚𝐬 𝐂𝐚𝐫𝐨𝐥", "A Christmas Carol")]
    [InlineData("Ed Lewis: Dentro il Tetto", "Dentro il Tetto")]
    [InlineData("Proiezione del film: «La Mappa di Vetro»", "La Mappa di Vetro")]
    [InlineData("Nuovo Cinema Paradiso: versione restaurata", "Nuovo Cinema Paradiso: versione restaurata")]
    [InlineData("Sala Cinema ED LEWIS proiezione del film:  ", "Sala Cinema ED LEWIS proiezione del film:")]
    [InlineData("Cinema all'aperto", "Cinema all'aperto")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void EdLewis_TheTitleOfAFilm_IsTheEventWithoutTheNameOfTheHall(string? title, string? expected)
    {
        Assert.Equal(expected, EdLewisConnector.FilmTitle(title));
    }

    [Fact]
    public async Task EdLewis_DoesNotAskALaterPageOffTheWebsiteOfTheCouncil()
    {
        PageHandler handler = new(new()
        {
            ["https://comune.montone.pg.it/eventi"] = (HttpStatusCode.OK, Montone("https://evil.example.test/carica")),
        });

        ScrapeResult result = await ScrapeAsync(handler, "cinema-ed-lewis", new DateOnly(2026, 9, 22), null);

        Assert.Equal(["https://comune.montone.pg.it/eventi"], handler.Asked);
        Assert.Equal(new TimeOnly(21, 0), Assert.Single(Assert.Single(Assert.Single(result.Films).Showings).Times));
    }

    [Fact]
    public async Task AstraSanGiustino_WaitsTheCrawlDelayOfTheWebsite_AndAsksTheProgrammeWithoutARedirect()
    {
        Assert.Equal(TimeSpan.FromSeconds(10), AstraSanGiustinoConnector.CrawlDelay);
        PageHandler handler = new(new()
        {
            ["https://www.astrazioni.net/programmazione"] = (HttpStatusCode.OK, "<div class=\"view-eventi-astra\"></div>"),
        });

        ScrapeResult result = await ScrapeAsync(handler, "cinema-teatro-astra-san-giustino", new DateOnly(2026, 9, 22), null);

        Assert.Equal(["https://www.astrazioni.net/programmazione"], handler.Asked);
        Assert.Empty(result.Films);
        Assert.Empty(result.Errors);
    }

    private static string Montone(string loadUrl) =>
        $$$"""<explore-info load-url="{{{loadUrl}}}" :contents="[{&quot;id&quot;:1,&quot;title&quot;:&quot;Ed Lewis: Uno&quot;,&quot;infoable&quot;:{&quot;start_date&quot;:&quot;2026-09-22T19:00:00Z&quot;}}]"></explore-info>""";

    [Fact]
    public async Task MultisalaCorso_WaitsTheCrawlDelayOfTheWebsite_AndNeverAsksAnotherSite()
    {
        Assert.Equal(TimeSpan.FromSeconds(10), MultisalaCorsoConnector.CrawlDelay);
        PageHandler handler = new(new()
        {
            ["https://www.cinetusciavillage.it/mco"] = (HttpStatusCode.OK, """
                <div class="view-filmday"><div class="view-content">
                <div class="views-row"><div class="views-field-title"><a href="https://evil.example.test/film/uno">Uno</a></div></div>
                <div class="views-row"><div class="views-field-title"><a href="https://www.cinetusciavillage.it:8443/film/due">Due</a></div></div>
                <div class="views-row"><div class="views-field-title"><a href="javascript:alert(1)">Tre</a></div></div>
                <div class="views-row"><div class="views-field-title"><a href="/film/quattro">Quattro</a></div></div>
                </div></div>
                """),
        });

        await ScrapeAsync(handler, "multisala-corso", new DateOnly(2026, 9, 22), null);

        Assert.Equal(["https://www.cinetusciavillage.it/mco", "https://www.cinetusciavillage.it/film/quattro"], handler.Asked);
    }

    [Fact]
    public async Task MultisalaCorso_WhenAFilmPageIsRefused_AsksNothingElse_AndGivesNoFilm()
    {
        PageHandler handler = new(new()
        {
            ["https://www.cinetusciavillage.it/mco"] = (HttpStatusCode.OK, """
                <div class="view-filmday"><div class="view-content">
                <div class="views-row"><div class="views-field-title"><a href="/film/uno">Uno</a></div></div>
                <div class="views-row"><div class="views-field-title"><a href="/film/due">Due</a></div></div>
                <div class="views-row"><div class="views-field-title"><a href="/film/tre">Tre</a></div></div>
                </div></div>
                """),
            ["https://www.cinetusciavillage.it/film/uno"] = (HttpStatusCode.OK, """
                <div class="view-display-id-pp_film_prog"><table><tr><td><span property="dc:date" content="2026-09-22T00:00:00+02:00"></span></td><td class="views-field-field-orari">21.00</td></tr></table></div>
                """),
            ["https://www.cinetusciavillage.it/film/due"] = (HttpStatusCode.Forbidden, string.Empty),
        });

        ScrapeResult result = await ScrapeAsync(handler, "multisala-corso", new DateOnly(2026, 9, 22), null);

        Assert.Equal(3, handler.Asked.Count);
        Assert.Empty(result.Films);
        Assert.Equal("detail", Assert.Single(result.Errors).Phase);
    }

    [Fact]
    public async Task Monicelli_WithoutDays_ReadsTheEightDaysFromToday_AndAsksOnlyTheHomePage()
    {
        PageHandler handler = new(new()
        {
            ["https://www.cinemanarni.com/"] = (HttpStatusCode.OK, "<ul><li><h4>Uno</h4><h5>MAR 22 ORE 21.00<br>MAR 29 ORE 21.00<br>MER 30 ORE 21.00</h5></li></ul>"),
        });

        ScrapeResult result = await ScrapeAsync(handler, "cinema-monicelli", new DateOnly(2026, 9, 22), null);

        Assert.Equal(["https://www.cinemanarni.com/"], handler.Asked);
        Assert.Equal([new DateOnly(2026, 9, 22), new DateOnly(2026, 9, 29)], Assert.Single(result.Films).Showings.Select(s => s.Date));
    }

    /// <summary>A page that was not updated for months: its days cannot be placed, so its showings are not given wrong dates.</summary>
    [Fact]
    public async Task AstraGubbio_WhenNoNearMonthHasThatMonday_RecordsAnErrorAndNoFilm()
    {
        PageHandler handler = new(new()
        {
            // Monday 13 exists in July 2026, and not in August, September or October.
            ["https://www.cinemaastra.com/"] = (HttpStatusCode.OK, """
                <div class="fw-tabs movies"><ul><li><a href="#Mon">Lun 13</a></li></ul>
                <div class="row movie-tabs"><h3>Uno</h3><ul class="show-times"><li class="mon-time"><span class="time">21:00</span></li></ul></div></div>
                """),
        });

        ScrapeResult result = await ScrapeAsync(handler, "cinema-astra-gubbio", new DateOnly(2026, 9, 22), null);

        Assert.Empty(result.Films);
        Assert.Equal("scrape", Assert.Single(result.Errors).Phase);
    }

    [Fact]
    public async Task ScrapeAsync_WaitsBetweenTheRequests()
    {
        PageHandler handler = new(new() { ["https://www.cinemametropolis.it/"] = (HttpStatusCode.OK, "<a href='/films/uno/'>Uno</a>") });
        using HttpClient http = new(handler);
        using CancellationTokenSource stop = new();

        Task<ScrapeResult> run = new MetropolisConnector(http, requestDelay: TimeSpan.FromMinutes(5)).ScrapeAsync(new DateOnly(2026, 9, 22), null, stop.Token);

        Assert.False(run.IsCompleted);
        Assert.Equal(["https://www.cinemametropolis.it/"], handler.Asked);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    /// <summary>A home page of PostModernissimo with one showing of each film on 2026-09-22.</summary>
    private static string PostModernissimoHome(params string[] titles)
    {
        IEnumerable<string> films = titles.Select((title, i) =>
            $$$"""{"id":{{{i}}},"title":"{{{title}}}","slug":"{{{i}}}","permalink":"https://www.postmodernissimo.com/films/{{{i}}}","shows":[{"date":"20260922","orario":"21:00"}]}""");
        return $"<script>self.__next_f.push([1,\"[{string.Join(',', films).Replace("\"", "\\\"", StringComparison.Ordinal)}]\"])</script>";
    }

    private static async Task<ScrapeResult> ScrapeAsync(PageHandler handler, string slug, DateOnly today, IReadOnlyList<DateOnly>? dates)
    {
        using HttpClient http = new(handler);
        return await Cinemas[slug].Create(http).ScrapeAsync(today, dates, CancellationToken.None);
    }

    private static DateOnly DateOf(JsonElement value) => DateOnly.Parse(value.GetString()!, CultureInfo.InvariantCulture);

    private static JsonElement ReadJson(string path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }
}
