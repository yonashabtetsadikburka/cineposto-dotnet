using System.Net;
using System.Text.RegularExpressions;

namespace CinePosto.Web.Tests.Calendar;

/// <summary>
/// "Promemoria nel calendario" on the film page and the addresses that answer it, from the fake Api of
/// <see cref="TestSite"/>: on 22 September 2026, at 14:37 in Rome, "Nebbia sul Lago" (100 minutes) is at UCI Perugia
/// at 14:10, 15:20 and 21:00 and at Cinema Castello at 18:00 (VO).
/// </summary>
public sealed partial class ReminderPageTests(SiteFixture fixture) : IClassFixture<SiteFixture>
{
    private const string FilmPath = "/film/" + TestSite.KnownFilm;
    private const string WholeRegion = "cp_radius=tutta";

    private TestSite Site => fixture.Site;

    [Fact]
    public async Task ThePanel_OffersTheShowingsNotStarted_AndTheThreeAlarms()
    {
        string body = await PageAsync(FilmPath, WholeRegion);

        Assert.Contains("data-reminder-toggle aria-expanded=\"false\" aria-controls=\"reminder\" hidden>", body);
        Assert.Contains("<section class=\"reminder\" id=\"reminder\" aria-labelledby=\"reminderTitle\" tabindex=\"-1\" hidden>", body);
        Assert.Contains("<form class=\"reminder-form\" method=\"get\" action=\"/promemoria/ics\" data-reminder-form>", body);
        Assert.Equal(["uci-perugia/2026-09-22/15:20", "cinema-castello/2026-09-22/18:00", "uci-perugia/2026-09-22/21:00"], Values(body, "spettacolo"));
        Assert.Equal(["60", "1440", "0"], Values(body, "avviso"));
        Assert.Contains("<span>UCI Cinemas Perugia, 15:20</span>", body);
        Assert.Contains("<span>1 ora prima</span>", body);
        Assert.Contains("<span>1 giorno prima</span>", body);
        Assert.Contains("<span>All’inizio</span>", body);
        Assert.Contains("data-reminder-summary>Nebbia sul Lago, UCI Cinemas Perugia, martedì 22 settembre, dalle 15:20 alle 17:00. Avviso un’ora prima.</p>", body);
        Assert.Contains("formaction=\"/promemoria/google\" formtarget=\"_blank\">Apri in Google Calendar", body);
        Assert.Contains(">Scarica il file .ics</button>", body);
    }

    [Fact]
    public async Task ThePanel_FollowsTheFilters()
    {
        Assert.Equal(["cinema-castello/2026-09-22/18:00"], Values(await PageAsync(FilmPath + "?lingua=VO", WholeRegion), "spettacolo"));
    }

    [Fact]
    public async Task ThePanel_WithNothingLeft_SaysSo()
    {
        string body = await PageAsync(FilmPath + "?quando=mattina");

        Assert.Empty(Values(body, "spettacolo"));
        Assert.Contains("<p class=\"reminder-none\">Nessuno spettacolo disponibile con i filtri scelti.", body);
    }

    [Fact]
    public async Task TheIcsFile_IsTheShowingChosen()
    {
        (HttpStatusCode status, string body, HttpResponseMessage response) = await Site.GetAsync(Ics("uci-perugia/2026-09-22/21:00", "1440"));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("text/calendar", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("cineposto-nebbia-sul-lago-20260922-2100.ics", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        Assert.StartsWith("BEGIN:VCALENDAR\r\n", body, StringComparison.Ordinal);
        string unfolded = body.Replace("\r\n ", string.Empty, StringComparison.Ordinal);
        Assert.Contains("\r\nUID:nebbia-sul-lago.uci-perugia.20260922T2100@cineposto\r\n", unfolded, StringComparison.Ordinal);
        Assert.Contains("\r\nDTSTART;TZID=Europe/Rome:20260922T210000\r\n", unfolded, StringComparison.Ordinal);
        Assert.Contains("\r\nDTEND;TZID=Europe/Rome:20260922T224000\r\n", unfolded, StringComparison.Ordinal);
        Assert.Contains("\r\nLOCATION:UCI Cinemas Perugia\\, Viale Centova\\, 1/D\\, Perugia\r\n", unfolded, StringComparison.Ordinal);
        Assert.Contains("\\nBiglietti: https://ucicinemas.it", unfolded, StringComparison.Ordinal);
        // The test site has no public address, so the event has no link to the page of the film (ProxyTests).
        Assert.DoesNotContain("Scheda del film", unfolded, StringComparison.Ordinal);
        Assert.Contains("\r\nTRIGGER:-P1D\r\n", unfolded, StringComparison.Ordinal);
        Assert.Equal("noindex", response.Headers.GetValues("X-Robots-Tag").First());
    }

    [Fact]
    public async Task Google_SendsToAFilledEvent()
    {
        (HttpStatusCode status, _, HttpResponseMessage response) = await Site.GetAsync(
            Ics("cinema-castello/2026-09-22/18:00", "60").Replace("/promemoria/ics", "/promemoria/google", StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.Redirect, status);
        string location = response.Headers.Location!.AbsoluteUri;
        Assert.StartsWith("https://calendar.google.com/calendar/render?action=TEMPLATE&text=Nebbia%20sul%20Lago", location, StringComparison.Ordinal);
        Assert.Contains("&dates=20260922T160000Z/20260922T174000Z", location, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/promemoria/pdf?film=nebbia-sul-lago&spettacolo=uci-perugia/2026-09-22/21:00&avviso=60")]
    [InlineData("/promemoria/ics?film=non-esiste&spettacolo=uci-perugia/2026-09-22/21:00&avviso=60")]
    [InlineData("/promemoria/ics?film=nebbia-sul-lago&spettacolo=uci-perugia/2026-09-22/21:05&avviso=60")]
    [InlineData("/promemoria/ics?film=nebbia-sul-lago&spettacolo=cinema-castello/2026-09-22/21:00&avviso=60")]
    [InlineData("/promemoria/ics?film=nebbia-sul-lago&spettacolo=uci-perugia/2026-09-22/21:00&avviso=30")]
    [InlineData("/promemoria/ics?film=nebbia-sul-lago&avviso=60")]
    [InlineData("/promemoria/google?spettacolo=uci-perugia/2026-09-22/21:00&avviso=60")]
    public async Task AnythingButARealShowing_IsNotFound(string path)
    {
        (HttpStatusCode status, _, _) = await Site.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    private static string Ics(string showing, string alarm) =>
        $"/promemoria/ics?film={TestSite.KnownFilm}&spettacolo={Uri.EscapeDataString(showing)}&avviso={alarm}";

    private static List<string> Values(string body, string name) =>
        [.. Regex.Matches(body, $"<input type=\"radio\" name=\"{name}\" value=\"([^\"]*)\"").Select(m => m.Groups[1].Value)];

    private async Task<string> PageAsync(string path, string? cookie = null)
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync(path, cookie);
        Assert.Equal(HttpStatusCode.OK, status);
        return body;
    }
}
