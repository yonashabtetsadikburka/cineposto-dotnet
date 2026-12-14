using System.Globalization;
using System.Net;
using System.Text.Json;
using CinePosto.Connectors.SchemaOrg;
using CinePosto.Domain.Models;

namespace CinePosto.Connectors.Tests.SchemaOrg;

/// <summary>
/// The pages of <c>Golden/pages</c> are invented. The expected values come from the connectors of the Python project, run on
/// the same pages with the title and duration normalizers of the legacy project.
/// </summary>
public sealed class SchemaOrgConnectorTests
{
    private const string GoldenRoot = "Golden/pages";
    private const string Home = "https://cinema.example.test/";

    private static readonly SchemaOrgOptions TestCinema = new("test", "Test", "https://cinema.example.test", Home) { RequestDelay = TimeSpan.Zero };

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
            page => page.GetProperty("url").GetString()!,
            page => ((HttpStatusCode)page.GetProperty("status").GetInt32(), File.ReadAllText(Path.Combine(directory, page.GetProperty("body").GetString()!)))));
        SchemaOrgOptions options = SchemaOrgOptions.All.Single(o => o.CinemaSlug == slug) with { RequestDelay = TimeSpan.Zero };

        ScrapeResult actual = await ScrapeAsync(handler, options, DateOf(parameters.GetProperty("today")), [.. parameters.GetProperty("dates").EnumerateArray().Select(DateOf)]);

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
                    s.GetProperty("source_url").GetString() ?? options.ProgrammeUrl)),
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

        Assert.All(SchemaOrgOptions.All, o => Assert.All(
            new[] { "window", "no_showings", "malformed", "http500" }, name => Assert.Contains($"{name}/{o.CinemaSlug}", cases)));
    }

    [Fact]
    public async Task ScrapeAsync_NeverAsksAnotherSite_NorAPageThatIsNotNeeded()
    {
        string longText = new('a', 200);
        PageHandler handler = new(new()
        {
            [Home] = (HttpStatusCode.OK, JsonLd(
                Event("Uno", "https://evil.example.test/film/"),
                Event("Due", "http://cinema.example.test.evil.test/film/"),
                Event("Tre", "https://cinema.example.test:8443/film/"),
                Event("Quattro", "javascript:alert(1)"),
                Event("Cinque", Home + "cinque/", longText),
                Event("Sei", Home + "sei/", day: 1))),
        });

        ScrapeResult result = await ScrapeAsync(handler, TestCinema, new DateOnly(2026, 9, 22), [new DateOnly(2026, 9, 22)]);

        Assert.Equal([Home], handler.Asked);
        Assert.Equal(["Uno", "Due", "Tre", "Quattro", "Cinque"], result.Films.Select(f => f.Title));
        Assert.Equal(Home, result.Films[3].Showings[0].SourceUrl);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public async Task ScrapeAsync_AfterAFilmPageThatFails_AsksNoOther_AndKeepsTheShowings()
    {
        PageHandler handler = new(new()
        {
            [Home] = (HttpStatusCode.OK, JsonLd(Event("Uno", Home + "uno/"), Event("Due", Home + "due/"))),
            [Home + "uno/"] = (HttpStatusCode.Forbidden, string.Empty),
        });

        ScrapeResult result = await ScrapeAsync(handler, TestCinema, new DateOnly(2026, 9, 22), null);

        Assert.Equal([Home, Home + "uno/"], handler.Asked);
        Assert.Equal(2, result.Films.Count);
        Assert.Equal("detail", Assert.Single(result.Errors).Phase);
    }

    [Theory]
    [InlineData("2026-09-22")]
    [InlineData("domani")]
    [InlineData("")]
    public async Task ScrapeAsync_SkipsAnEventWithoutATimeOfDay(string start)
    {
        PageHandler handler = new(new() { [Home] = (HttpStatusCode.OK, JsonLd(new { type = "ScreeningEvent", name = "Uno", startDate = start })) });

        ScrapeResult result = await ScrapeAsync(handler, TestCinema, new DateOnly(2026, 9, 22), null);

        Assert.Empty(result.Films);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public async Task ScrapeAsync_WaitsBeforeEachRequestAfterTheFirst()
    {
        PageHandler handler = new(new() { [Home] = (HttpStatusCode.OK, JsonLd(Event("Uno", Home + "uno/"))) });
        using HttpClient http = new(handler);
        using CancellationTokenSource stop = new();

        Task<ScrapeResult> run = new SchemaOrgConnector(http, TestCinema with { RequestDelay = TimeSpan.FromMinutes(5) })
            .ScrapeAsync(new DateOnly(2026, 9, 22), null, stop.Token);

        Assert.False(run.IsCompleted);
        Assert.Equal([Home], handler.Asked);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    private static async Task<ScrapeResult> ScrapeAsync(PageHandler handler, SchemaOrgOptions options, DateOnly today, IReadOnlyList<DateOnly>? dates)
    {
        using HttpClient http = new(handler);
        return await new SchemaOrgConnector(http, options).ScrapeAsync(today, dates, CancellationToken.None);
    }

    private static object Event(string name, string filmUrl, string? description = null, int day = 22) => new
    {
        type = "ScreeningEvent",
        name,
        description,
        startDate = $"2026-09-{day:00}T21:00:00+02:00",
        workPresented = new { type = "Movie", url = filmUrl },
    };

    private static string JsonLd(params object[] items) =>
        $"<script type=\"application/ld+json\">{JsonSerializer.Serialize(items).Replace("\"type\"", "\"@type\"", StringComparison.Ordinal)}</script>";

    private static DateOnly DateOf(JsonElement value) => DateOnly.Parse(value.GetString()!, CultureInfo.InvariantCulture);

    private static JsonElement ReadJson(string path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }

    /// <summary>Answers from memory and records what was asked. An unknown address is a 404.</summary>
    private sealed class PageHandler(Dictionary<string, (HttpStatusCode Status, string Body)> pages) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.AbsoluteUri;
            Asked.Add(url);
            (HttpStatusCode status, string body) = pages.GetValueOrDefault(url, (HttpStatusCode.NotFound, string.Empty));
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
