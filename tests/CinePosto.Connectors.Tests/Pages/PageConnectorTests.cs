using System.Globalization;
using System.Net;
using System.Text.Json;
using CinePosto.Connectors.AstraGubbio;
using CinePosto.Connectors.Metropolis;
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
