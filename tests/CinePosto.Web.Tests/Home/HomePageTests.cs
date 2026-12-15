using System.Net;
using System.Text.RegularExpressions;

namespace CinePosto.Web.Tests.Home;

/// <summary>
/// The home as the server draws it, from the fake Api of <see cref="TestSite"/>: on 22 September 2026 "Nebbia sul Lago"
/// is at UCI Perugia at 14:10, 15:20 and 21:00 (Italian, 3D, Sala 1) and at Cinema Castello at 18:00 (original
/// language); "IL GATTO DEL FARO" is at UCI at 16:00. It is 14:37 in Rome.
/// </summary>
public sealed partial class HomePageTests(SiteFixture fixture) : IClassFixture<SiteFixture>
{
    private TestSite Site => fixture.Site;

    [Fact]
    public async Task TheHero_IsTheFilmWithMostShowingsLeft_WithItsCountdownAndNextTicket()
    {
        string body = await HomeAsync("/");

        Assert.Contains("<h1 class=\"hero-title\">Nebbia sul Lago</h1>", body);
        Assert.Contains("<p class=\"hero-meta\">Giallo, 100 minuti, in 2 cinema</p>", body);
        // UCI starts first (15:20): it is on top, with the gold countdown.
        Assert.Matches(Sentence("hero-lead is-countdown", "Prossimo spettacolo tra 43 minuti, UCI Cinemas Perugia"), body);
        Assert.Contains("aria-label=\"15:20, italiano, 3D, Sala 1, prossimo spettacolo\"", body);
        Assert.Contains("class=\"ticket is-next\" href=\"/cinema/uci-perugia?giorno=2026-09-22#film-nebbia-sul-lago\"", body);
        // The second slide is drawn too, hidden until the script shows it.
        Assert.Contains("<article class=\"hero-slide\" data-slide-index=\"1\" hidden=\"hidden\">", body);
        Assert.Contains("<h2 class=\"hero-title\">Il gatto del faro</h2>", body);
    }

    [Fact]
    public async Task TheGrid_ShowsTheNextTimes_AndLeadsToTheShowtimesOfTheFilm()
    {
        string body = await HomeAsync("/");

        Assert.Contains("<h2 id=\"filmsTitle\">In sala oggi, martedì 22 settembre</h2>", body);
        Assert.Contains("Orari aggiornati oggi alle 03:00 dai siti dei cinema.", body);
        Assert.Contains("<a href=\"/film/nebbia-sul-lago\">Nebbia sul Lago</a>", body);
        Assert.Contains("class=\"ticket is-next\" href=\"/film/nebbia-sul-lago#orari\"", body);
        // A time that has started is not in the grid.
        Assert.DoesNotContain("href=\"/film/nebbia-sul-lago#orari\" data-time=\"14:10\"", body);
    }

    [Fact]
    public async Task TheCinemaBlocks_HaveAnAvatar_TheirFilms_AndASmallLinkToTheirWebsite()
    {
        string body = await HomeAsync("/");

        Assert.Contains("<span class=\"cinema-avatar chain-uci\" aria-hidden=\"true\">", body);
        Assert.Contains("<img src=\"/assets/uci.png\"", body);
        Assert.Matches(new Regex("<span class=\"cinema-avatar chain-independent\" aria-hidden=\"true\">\\s*CC\\s*</span>"), body);
        Assert.Contains("href=\"https://ucicinemas.it\" target=\"_blank\" rel=\"noopener\">Biglietti sul sito del cinema", body);
        // A start time of today that has gone by is no longer a ticket: it is listed under the grid.
        Assert.DoesNotContain("data-time=\"14:10\"", body[body.IndexOf("class=\"container section-cinemas\"", StringComparison.Ordinal)..]);
        Assert.Contains("<p class=\"started-times\">Già iniziato: 14:10</p>", body);
        Assert.Contains("<div class=\"row-times\" data-row-times data-limit=\"6\" data-started=\"14:10\">", body);
        Assert.Contains("aria-label=\"18:00, lingua originale\"", body);
        // A row with nothing started has an empty, hidden line; with six times or fewer there is no "+N" ticket.
        Assert.Contains("<p class=\"started-times\" hidden=\"hidden\"></p>", body);
        Assert.DoesNotContain("data-more", body);
        string blocks = body[body.IndexOf("class=\"container section-cinemas\"", StringComparison.Ordinal)..];
        Assert.DoesNotContain("ticket is-next", blocks);
    }

    [Fact]
    public async Task TheDayBar_IsMadeOfLinks_WithTheDayShownMarked()
    {
        string body = await HomeAsync("/");

        Assert.Contains("<a class=\"day\" href=\"/\" aria-label=\"Oggi, martedì 22 settembre\" aria-current=\"date\"><span class=\"day-name\">Oggi</span><span class=\"day-number\">22</span></a>", body);
        Assert.Contains("<a class=\"day\" href=\"/?giorno=2026-09-23\" aria-label=\"mercoledì 23 settembre\"><span class=\"day-name\">Mer</span>", body);
        Assert.Equal(8, Regex.Matches(body, "<a class=\"day\"").Count);
    }

    [Fact]
    public async Task ADayWithoutShowings_PointsToTheNextDayThatHasSome()
    {
        string body = await HomeAsync("/?giorno=2026-09-23");

        Assert.Contains("Nessuna proiezione il 23 set.", body);
        Assert.Contains("<a class=\"text-link\" href=\"/?giorno=2026-09-24\">Vedi 24 set</a>", body);
        Assert.DoesNotContain("class=\"hero\"", body);
    }

    [Theory]
    [InlineData("/?giorno=domani")]
    [InlineData("/?giorno=2026-02-30")]
    public async Task ADayThatIsNotADate_ShowsTheDefaultDay(string path)
    {
        string body = await HomeAsync(path);

        Assert.Contains("aria-current=\"date\"><span class=\"day-name\">Oggi</span>", body);
    }

    [Fact]
    public async Task ACityChip_KeepsOnlyItsCinemas_AndIsMarkedPressed()
    {
        string body = await HomeAsync("/?citta=Perugia");

        Assert.Contains("name=\"citta\" value=\"Perugia\" aria-pressed=\"true\"", body);
        Assert.Contains("name=\"citta\" value=\"tutti\" aria-pressed=\"false\"", body);
        Assert.DoesNotContain("<h3 id=\"cinema-cinema-castello\">", body);
        Assert.Contains("<h3 id=\"cinema-uci-perugia\">", body);
        // The links of the days keep the chosen city.
        Assert.Contains("href=\"/?giorno=2026-09-23&amp;citta=Perugia\"", body);
    }

    [Fact]
    public async Task AChosenCity_OrdersByDistance_AndTheHeroTakesTheNearestCinema()
    {
        // Città di Castello, with every city of the region: its cinema is the nearest, so the hero starts with it,
        // although UCI starts first. The cookie is sent as the server writes it, escaped.
        string body = await HomeAsync("/?citta=tutti", "cp_city=Citt%C3%A0%20di%20Castello");

        Assert.Contains("<span class=\"city-name\" aria-hidden=\"true\">Città di Castello</span>", body);
        Assert.Matches(Sentence("hero-lead", "Prossimo spettacolo alle 18:00, Cinema Castello"), body);
        Assert.Contains("<span class=\"cinema-city\">Città di Castello, a 0,0 km</span>", body);
        Assert.Contains("<span class=\"cinema-city\">Perugia, a 42 km</span>", body);
        Assert.True(body.IndexOf("id=\"cinema-cinema-castello\"", StringComparison.Ordinal) < body.IndexOf("id=\"cinema-uci-perugia\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutAChoice_TheWholeRegionIsMeasuredFromTheDefaultCity()
    {
        string body = await HomeAsync("/");

        Assert.Contains("<span class=\"cinema-city\">Perugia, a 0,0 km</span>", body);
        Assert.Contains("<span class=\"cinema-city\">Città di Castello, a 42 km</span>", body);
    }

    [Fact]
    public async Task OnAnotherDay_EveryTimeIsATicket_AndNoLineSaysStarted()
    {
        // Late on the 21st the times of the 22nd have not started, whatever their hour.
        await using TestSite site = await TestSite.StartAsync(now: new DateTimeOffset(2026, 9, 21, 20, 0, 0, TimeSpan.Zero));

        (_, string body, _) = await site.GetAsync("/?giorno=2026-09-22");

        string blocks = body[body.IndexOf("class=\"container section-cinemas\"", StringComparison.Ordinal)..];
        Assert.Contains("data-time=\"14:10\"", blocks);
        Assert.DoesNotContain("<p class=\"started-times\">", blocks);
    }

    [Fact]
    public async Task OldData_OpensOnTheLastDay_WithANotice()
    {
        await using TestSite site = await TestSite.StartAsync(now: new DateTimeOffset(2026, 9, 25, 10, 0, 0, TimeSpan.Zero));

        (HttpStatusCode status, string body, _) = await site.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Programmazione del 24/09/2026 — dati non aggiornati", body);
        // The day shown comes before the week of today in the bar.
        Assert.Contains("<a class=\"day\" href=\"/?giorno=2026-09-24\" aria-label=\"giovedì 24 settembre\" aria-current=\"date\">", body);
        Assert.Equal(9, Regex.Matches(body, "<a class=\"day\"").Count);
    }

    [Fact]
    public async Task TheHome_HasTheEnglishTexts_WhenEnglishWasChosen()
    {
        string body = await HomeAsync("/", "cp_lang=en");

        Assert.Contains("Next showing in 43 minutes, UCI Cinemas Perugia", body);
        Assert.Contains("aria-label=\"15:20, Italian, 3D, Sala 1, next showing\"", body);
        Assert.Contains("<h2 id=\"filmsTitle\">", body);
    }

    private async Task<string> HomeAsync(string path, string? cookie = null)
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync(path, cookie);
        Assert.Equal(HttpStatusCode.OK, status);
        return body;
    }

    private static Regex Sentence(string className, string text) =>
        new($"<p class=\"{Regex.Escape(className)}\" data-lead data-cinema=\"[^\"]*\">{Regex.Escape(text)}</p>");
}
