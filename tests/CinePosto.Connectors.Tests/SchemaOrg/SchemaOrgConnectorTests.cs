using System.Net;
using System.Text.Json;
using CinePosto.Connectors.SchemaOrg;
using CinePosto.Connectors.Tests.Pages;
using CinePosto.Domain.Models;

namespace CinePosto.Connectors.Tests.SchemaOrg;

/// <summary>What the golden cases of <see cref="PageConnectorTests"/> do not cover.</summary>
public sealed class SchemaOrgConnectorTests
{
    private const string Home = "https://cinema.example.test/";

    private static readonly SchemaOrgOptions TestCinema = new("test", "Test", "https://cinema.example.test", Home) { RequestDelay = TimeSpan.Zero };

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
}
