using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CinePosto.Web.Tests.Cinemas;

/// <summary>
/// The page of one cinema as the server draws it, from the fake Api of <see cref="TestSite"/>: on 22 September 2026 UCI
/// Perugia has "Nebbia sul Lago" at 14:10, 15:20 and 21:00 (Italian, 3D, Sala 1) and "IL GATTO DEL FARO" at 16:00,
/// whose showing links its ticket page. It is 14:37 in Rome.
/// </summary>
public sealed partial class CinemaPageTests(SiteFixture fixture) : IClassFixture<SiteFixture>
{
    private TestSite Site => fixture.Site;

    [Fact]
    public async Task ThePage_IsDrawnOnTheServer_WithBreadcrumbsAndTheCinema()
    {
        string body = await PageAsync("/cinema/uci-perugia");

        Assert.Contains("<title>UCI Cinemas Perugia — CinePosto</title>", body);
        Assert.Contains("data-page=\"cinema\"", body);
        Assert.Contains("<a href=\"/cinema\">Cinema</a>", body);
        Assert.Contains("<a href=\"/cinema/umbria\">Umbria</a>", body);
        Assert.Contains("<a href=\"/cinema/umbria/perugia/perugia\">Perugia</a>", body);
        Assert.Contains("<span aria-current=\"page\">UCI Cinemas Perugia</span>", body);
        Assert.Contains("<h1 class=\"cinema-page-title\">UCI Cinemas Perugia</h1>", body);
        Assert.Matches("<img src=\"/v/[0-9a-f]{12}/assets/uci\\.png\"", body);
        Assert.Contains("<p>Perugia, nella tua città</p>", body);
        // The website once, under the films: each time is already the link to its own ticket page.
        Assert.DoesNotContain("small-link\" href=\"https://ucicinemas.it\"", body);
        Assert.Contains("<p class=\"cinema-schedule-foot\"><a class=\"text-link\" href=\"https://ucicinemas.it\" target=\"_blank\" rel=\"noopener\">Biglietti sul sito del cinema<span class=\"sr-only\">, si apre in una nuova scheda</span></a></p>", body);
        Assert.True(body.IndexOf("cinema-schedule-foot", StringComparison.Ordinal) > body.LastIndexOf("class=\"screening\"", StringComparison.Ordinal));
        Assert.Contains("name=\"segui\" value=\"uci-perugia\" aria-pressed=\"false\">Segui</button>", body);
        // No script draws the content any more.
        Assert.DoesNotContain("cinema.js", body);
    }

    [Fact]
    public async Task ARow_HasTheTimesStillToStart_AndListsTheStartedOnesApart()
    {
        string row = Row(await PageAsync("/cinema/uci-perugia"), "nebbia-sul-lago");

        Assert.Contains("<a class=\"screening-title\" href=\"/film/nebbia-sul-lago\">Nebbia sul Lago</a>", row);
        Assert.Contains("<div class=\"row-times\" data-row-times data-limit=\"6\" data-started=\"14:10\">", row);
        // The times that started are behind "1 già iniziato", closed, and are not links.
        Assert.Contains("<details class=\"started-times\">", row);
        Assert.Contains("<summary><span data-started-count>1 già iniziato</span>", row);
        Assert.Contains("<span class=\"ticket is-started\">14:10</span>", row);
        Assert.DoesNotContain("<details class=\"started-times\" open", row);
        Assert.DoesNotContain("data-time=\"14:10\"", row);
        Assert.Contains("data-time=\"15:20\"", row);
        Assert.Contains("data-time=\"21:00\"", row);
        // No ticket page: a time, not a link, with its full name for screen readers; never a next or red ticket.
        Assert.Contains("<span class=\"ticket is-plain is-later\" data-time=\"15:20\" data-date=\"2026-09-22\"><span aria-hidden=\"true\">15:20</span><span class=\"ticket-mark\" aria-hidden=\"true\">3D</span><span class=\"sr-only\">15:20, italiano, 3D, Sala 1</span></span>", row);
        Assert.DoesNotContain("is-next", row);
        Assert.DoesNotContain("data-more", row);
    }

    [Fact]
    public async Task ATimeWithATicketPage_IsTheLinkToIt()
    {
        string row = Row(await PageAsync("/cinema/uci-perugia"), "il-gatto-del-faro");

        Assert.Contains("<a class=\"ticket is-later\" href=\"https://ucicinemas.it/film/il-gatto-del-faro\" target=\"_blank\" rel=\"noopener\" data-time=\"16:00\"", row);
        Assert.Contains("aria-label=\"16:00, italiano, 2D, biglietti sul sito del cinema, si apre in una nuova scheda\"", row);
        Assert.Contains("<details class=\"started-times\" hidden=\"hidden\">", row);
    }

    [Fact]
    public async Task TheFilms_AreInTheOrderOfTheirNextTime()
    {
        // Nebbia sul Lago next at 15:20, then Il gatto del faro at 16:00, although the cat comes first by title.
        string body = await PageAsync("/cinema/uci-perugia");

        Assert.True(body.IndexOf("id=\"film-nebbia-sul-lago\"", StringComparison.Ordinal) < body.IndexOf("id=\"film-il-gatto-del-faro\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OnAnotherDay_NothingHasStarted()
    {
        await using TestSite site = await TestSite.StartAsync(now: new DateTimeOffset(2026, 9, 21, 20, 0, 0, TimeSpan.Zero));

        (_, string body, _) = await site.GetAsync("/cinema/uci-perugia?giorno=2026-09-22");

        string row = Row(body, "nebbia-sul-lago");
        Assert.Contains("data-time=\"14:10\"", row);
        Assert.Contains("<details class=\"started-times\" hidden=\"hidden\">", row);
        Assert.Contains("<h2 class=\"cinema-schedule-title\" id=\"scheduleTitle\">In programma martedì 22 settembre</h2>", body);
    }

    [Fact]
    public async Task TheDays_AreThoseOfTheCinema_AndADayWithoutShowingsPointsToTheNext()
    {
        string body = await PageAsync("/cinema/uci-perugia");

        Assert.Contains("<h2 class=\"cinema-schedule-title\" id=\"scheduleTitle\">In programma oggi, martedì 22 settembre</h2>", body);
        Assert.Contains("<a class=\"day\" href=\"/cinema/uci-perugia\" aria-label=\"Oggi, martedì 22 settembre\" aria-current=\"date\">", body);
        Assert.Contains("<a class=\"day\" href=\"/cinema/uci-perugia?giorno=2026-09-24\" aria-label=\"giovedì 24 settembre\">", body);
        Assert.Equal(2, Regex.Matches(body, "<a class=\"day\"").Count);

        // The 24th is in the calendar of UCI, but the fake Api has no showings for it.
        string other = await PageAsync("/cinema/uci-perugia?giorno=2026-09-24");
        Assert.Contains("Nessuna proiezione il 24 set.", other);
    }

    [Theory]
    [InlineData("/cinema/uci-perugia?giorno=domani")]
    [InlineData("/cinema/uci-perugia?giorno=2026-09-23")]
    public async Task ADayThatIsNotOneOfTheCinema_ShowsTheDefaultDay(string path)
    {
        string body = await PageAsync(path);

        Assert.Contains("aria-label=\"Oggi, martedì 22 settembre\" aria-current=\"date\"", body);
    }

    [Fact]
    public async Task AFollowedCinema_SaysSo()
    {
        string body = await PageAsync("/cinema/uci-perugia", "cp_follow=uci-perugia");

        Assert.Contains("name=\"nonseguire\" value=\"uci-perugia\" aria-pressed=\"true\">Seguito</button>", body);
    }

    [Fact]
    public async Task TheStructuredData_DescribeTheCinemaAndItsShowingsOfTheDay()
    {
        string body = await PageAsync("/cinema/uci-perugia");

        Match script = Regex.Match(body, "<script type=\"application/ld\\+json\">(.*?)</script>", RegexOptions.Singleline);
        Assert.True(script.Success);
        using JsonDocument json = JsonDocument.Parse(script.Groups[1].Value);
        JsonElement[] graph = [.. json.RootElement.GetProperty("@graph").EnumerateArray()];
        Assert.Equal("MovieTheater", graph[0].GetProperty("@type").GetString());
        Assert.Equal("https://ucicinemas.it", graph[0].GetProperty("sameAs").GetString());
        // Every time of the day, also those that started: 3 of Nebbia sul Lago and 1 of the other film.
        Assert.Equal(4, graph.Count(g => g.GetProperty("@type").GetString() == "ScreeningEvent"));
        JsonElement gatto = graph.Single(g => g.TryGetProperty("offers", out _));
        Assert.Equal("2026-09-22T16:00:00+02:00", gatto.GetProperty("startDate").GetString());
        Assert.Equal("https://ucicinemas.it/film/il-gatto-del-faro", gatto.GetProperty("offers").GetProperty("url").GetString());
    }

    [Fact]
    public async Task AnUnknownCinema_IsARealNotFound()
    {
        (HttpStatusCode status, _, _) = await Site.GetAsync("/cinema/non-esiste");

        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    private static string Row(string body, string filmSlug)
    {
        int from = body.IndexOf($"<li class=\"screening\" id=\"film-{filmSlug}\">", StringComparison.Ordinal);
        Assert.True(from >= 0, $"The row of {filmSlug} is not in the page.");
        return body[from..body.IndexOf("</li>", from, StringComparison.Ordinal)];
    }

    private async Task<string> PageAsync(string path, string? cookie = null)
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync(path, cookie);
        Assert.Equal(HttpStatusCode.OK, status);
        return body;
    }
}
