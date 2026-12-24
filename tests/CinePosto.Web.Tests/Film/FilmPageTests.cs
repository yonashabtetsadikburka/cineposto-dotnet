using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CinePosto.Web.Tests.Film;

/// <summary>
/// The film page as the server draws it, from the fake Api of <see cref="TestSite"/>: on 22 September 2026 "Nebbia sul
/// Lago" is at UCI Perugia at 14:10, 15:20 and 21:00 (ITA, 3D, Sala 1) and at Cinema Castello at 18:00 (VO). It is
/// 14:37 in Rome.
/// </summary>
public sealed class FilmPageTests(SiteFixture fixture) : IClassFixture<SiteFixture>
{
    private const string Path = "/film/" + TestSite.KnownFilm;
    private const string WholeRegion = "cp_radius=tutta";

    private TestSite Site => fixture.Site;

    [Fact]
    public async Task TheFilm_HasItsBreadcrumbs_TitleAndMeta()
    {
        string body = await PageAsync(Path, WholeRegion);

        Assert.Contains("<span aria-current=\"page\">Nebbia sul Lago</span>", body);
        Assert.Contains("<h1 class=\"film-heading\">Nebbia sul Lago</h1>", body);
        Assert.Contains("<p class=\"film-meta-line\">100 minuti, Giallo</p>", body);
        Assert.Contains("<p class=\"film-synopsis\" id=\"synopsis\">Una trama &lt;inventata&gt; per i test.</p>", body);
        // The synopsis of a cinema comes before the one of TMDB, which is then not in the page.
        Assert.DoesNotContain("La trama del catalogo", body, StringComparison.Ordinal);
        Assert.DoesNotContain("film-synopsis-source", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "Trama da TMDB")]
    [InlineData("cp_lang=en", "Synopsis from TMDB")]
    public async Task AFilmThatNoCinemaDescribes_HasTheSynopsisOfTmdb_AndSaysSo(string? cookie, string source)
    {
        string body = await PageAsync("/film/il-gatto-del-faro", cookie);

        Assert.Contains("<p class=\"film-synopsis\" id=\"synopsis\">La trama &lt;del catalogo&gt; per i test.</p>", body);
        Assert.Contains($"<p class=\"film-synopsis-source\">{source}</p>", body);
    }

    [Fact]
    public async Task TheTrailer_IsAButtonAndAClosedPanel_WithNothingFromYouTubeInThePage()
    {
        string body = await PageAsync(Path, WholeRegion);

        Assert.Contains("<button type=\"button\" class=\"film-action\" data-trailer-toggle aria-expanded=\"false\" aria-controls=\"trailer\" hidden>", body);
        Assert.Contains($"<section class=\"trailer\" id=\"trailer\" aria-label=\"Trailer\" data-trailer=\"{TestSite.KnownTrailer}\" data-frame-title=\"Trailer di Nebbia sul Lago\" tabindex=\"-1\" hidden>", body);
        Assert.Contains(">Riproduci il trailer</button>", body);
        Assert.Contains("<p class=\"trailer-note\">Il video viene caricato da YouTube solo quando premi Riproduci.</p>", body);
        Assert.Contains("<a href=\"https://www.youtube.com/t/terms\" target=\"_blank\" rel=\"noopener\">Termini di YouTube", body);
        Assert.Contains("<a href=\"https://policies.google.com/privacy\" target=\"_blank\" rel=\"noopener\">Privacy di Google", body);
        Assert.Contains("<span>Trailer in italiano, da YouTube</span>", body);
        Assert.Contains("data-trailer-close>Chiudi</button>", body);
        // The player is put in by the script after "Riproduci": the page has no frame and no address of the player.
        Assert.DoesNotContain("<iframe", body, StringComparison.Ordinal);
        Assert.DoesNotContain("youtube-nocookie", body, StringComparison.Ordinal);
        Assert.DoesNotContain("results?search_query", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-id")]
    [InlineData("dQw4w9WgXc\"")]
    public async Task WithoutAValidTrailer_ThereIsNoButtonAndNoPanel(string key)
    {
        await using TestSite site = await TestSite.StartAsync(trailerKey: key);

        (HttpStatusCode status, string body, _) = await site.GetAsync(Path);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("data-trailer", body, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"trailer\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheShowtimes_MarkOneNextTicket_KeepStartedOnesGrey_AndSayHowLongToTheNext()
    {
        string body = await PageAsync(Path, WholeRegion);

        Assert.Contains("<p aria-live=\"polite\">2 cinema, 4 spettacoli in tutta l’Umbria</p>", body);
        Assert.Contains("<p class=\"film-lead is-countdown\" data-film-lead data-cinema=\"UCI Cinemas Perugia\">Prossimo spettacolo tra 43 minuti, UCI Cinemas Perugia</p>", body);
        Assert.Single(Regex.Matches(body, "class=\"ticket film-ticket is-next\""));
        // Italian and 3D are what most times of the day are: the time shows no mark, its label says everything.
        Assert.Contains("aria-label=\"15:20, italiano, 3D, Sala 1, prossimo spettacolo\">15:20</a>", body);
        // A time that has started is grey and not a link, and says so in words.
        Assert.Contains("<span class=\"ticket film-ticket is-past\" data-time=\"14:10\" data-base=\"14:10, italiano, 3D, Sala 1\"><span class=\"ticket-face\" aria-hidden=\"true\">14:10</span><span class=\"sr-only\">14:10, italiano, 3D, Sala 1, già iniziato</span></span>", body);
        Assert.DoesNotContain("data-time=\"14:10\" aria-label", body);
        Assert.Contains("href=\"/cinema/uci-perugia?giorno=2026-09-22#film-nebbia-sul-lago\"", body);
        Assert.Contains("href=\"https://ucicinemas.it\" target=\"_blank\" rel=\"noopener\">Biglietti sul sito del cinema", body);
        Assert.Contains("href=\"/cinema?vista=mappa&amp;cinema=uci-perugia\"", body);
    }

    [Fact]
    public async Task ATimeWithATicketPage_IsTheTicket_TheOthersLeadToTheCinema()
    {
        string body = await PageAsync(Path, WholeRegion);

        // Cinema Castello sells the 18:00 on its website: the time opens that page, in a new tab.
        Assert.Contains("<a class=\"ticket film-ticket is-later\" href=\"https://cinemacastello.example/biglietti\" target=\"_blank\" rel=\"noopener\" data-time=\"18:00\"", body);
        Assert.Contains("aria-label=\"18:00, lingua originale, biglietti sul sito del cinema, si apre in una nuova scheda\"", body);
        // UCI has no ticket page for its showings: the times lead to its programme and say nothing of a purchase.
        Assert.Contains("<a class=\"ticket film-ticket is-later\" href=\"/cinema/uci-perugia?giorno=2026-09-22#film-nebbia-sul-lago\" data-time=\"21:00\" data-base=\"21:00, italiano, 3D, Sala 1\" aria-label=\"21:00, italiano, 3D, Sala 1\">", body);
    }

    [Fact]
    public async Task TheFilters_OfferOnlyWhatChangesForThisFilm()
    {
        string body = await PageAsync(Path, WholeRegion);

        // Two languages that day: the filter is offered. One format only: no filter.
        Assert.Contains("<input type=\"radio\" name=\"lingua\" value=\"\" checked=\"checked\" /><span>Tutte</span>", body);
        Assert.Contains("<input type=\"radio\" name=\"lingua\" value=\"VO\" /><span>Originale</span>", body);
        Assert.DoesNotContain("name=\"formato\"", body);
        Assert.Contains("<input type=\"hidden\" name=\"giorno\" value=\"2026-09-22\" />", body);
        // There is always a place, the default city at least: the first order is by distance.
        Assert.Contains("<input type=\"radio\" name=\"ordina\" value=\"\" checked=\"checked\" /><span>Vicino a te</span>", body);
        Assert.Contains("data-filters-apply>Mostra 4 spettacoli</button>", body);
    }

    [Fact]
    public async Task WhenNothingChanges_ThereIsNoButton()
    {
        // One cinema with one showing.
        string body = await PageAsync("/film/il-gatto-del-faro");

        Assert.Contains("1 cinema, 1 spettacolo", body);
        Assert.DoesNotContain("filter-button", body);
        Assert.DoesNotContain("filtersPanel", body);
    }

    [Fact]
    public async Task OnlyATimeThatDiffersFromMostOthers_HasAMark_AndItsCardSaysWhatTheOthersAre()
    {
        string body = await PageAsync(Path, WholeRegion);
        string castello = Between(body, "Cinema Castello</a></h3>", "</article>");
        string uci = Between(body, "UCI Cinemas Perugia</a></h3>", "</article>");

        Assert.Contains("<small class=\"ticket-sub\" aria-hidden=\"true\">VO</small>", castello);
        Assert.Contains("<p class=\"usual-note\">Se non indicato altrimenti: italiano, 3D.</p>", castello);
        Assert.DoesNotContain("ticket-sub", uci);
        Assert.DoesNotContain("usual-note", uci);
        // Three times: no bands.
        Assert.DoesNotContain("ticket-band", body);
    }

    [Fact]
    public async Task TheOrder_IsNotCountedAsAFilter_AndAzzeraClearsItToo()
    {
        string body = await PageAsync(Path + "?giorno=2026-09-22&lingua=ITA&ordina=nome", WholeRegion);

        Assert.Contains("<input type=\"radio\" name=\"ordina\" value=\"nome\" checked=\"checked\" />", body);
        Assert.Contains("<span class=\"sr-only\">, 1 attivo</span>", body);
        Assert.Contains($"href=\"{Path}?giorno=2026-09-22#orari\" data-filters-reset>Azzera</a>", body);
    }

    [Fact]
    public async Task AFilter_KeepsOnlyItsShowings_AndCanBeRemoved()
    {
        string body = await PageAsync(Path + "?giorno=2026-09-22&lingua=VO", WholeRegion);

        Assert.Contains("<p aria-live=\"polite\">1 cinema, 1 spettacolo in tutta l’Umbria</p>", body);
        Assert.Contains("<input type=\"radio\" name=\"lingua\" value=\"VO\" checked=\"checked\" />", body);
        Assert.Contains($"<a class=\"filter-chip\" href=\"{Path}?giorno=2026-09-22#orari\" aria-label=\"Rimuovi il filtro Originale\">", body);
        Assert.Contains("data-filters-apply>Mostra 1 spettacolo</button>", body);
        Assert.DoesNotContain("data-cinema=\"UCI Cinemas Perugia\"", body);
    }

    [Fact]
    public async Task FiltersThatMatchNothing_ShowTheEmptyState()
    {
        string body = await PageAsync(Path + "?lingua=VO&quando=pomeriggio", WholeRegion);

        Assert.Contains("Nessuno spettacolo con questi filtri", body);
        Assert.Contains("#orari\">Azzera i filtri</a>", body);
        Assert.Contains("<p aria-live=\"polite\">0 cinema, 0 spettacoli in tutta l’Umbria</p>", body);
    }

    [Fact]
    public async Task UnknownValues_AreIgnored()
    {
        string body = await PageAsync(Path + "?lingua=klingon&ordina=prezzo&giorno=ieri", WholeRegion);

        Assert.Contains("<p aria-live=\"polite\">2 cinema, 4 spettacoli in tutta l’Umbria</p>", body);
        Assert.DoesNotContain("class=\"filter-chip\"", body);
    }

    [Fact]
    public async Task AChosenCity_OrdersByDistanceFromIt()
    {
        string body = await PageAsync(Path, "cp_city=Citt%C3%A0%20di%20Castello; cp_radius=50");

        Assert.Contains("value=\"\" checked=\"checked\" /><span>Vicino a te</span>", body);
        Assert.Contains("<p class=\"film-cinema-sub\">Città di Castello, nella tua città</p>", body);
        Assert.True(body.IndexOf("Cinema Castello</a></h3>", StringComparison.Ordinal) < body.IndexOf("UCI Cinemas Perugia</a></h3>", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OnlyTheCinemasOfTheArea_AreShown_AndTheOthersAreOneStepAway()
    {
        string body = await PageAsync(Path);

        Assert.Contains("<p aria-live=\"polite\">1 cinema, 3 spettacoli a Perugia e dintorni</p>", body);
        Assert.DoesNotContain("Cinema Castello</a></h3>", body);
        Assert.Contains("<p>In programma anche in 1 cinema più lontano.</p>", body);
        Assert.Contains($"<input type=\"hidden\" name=\"ritorno\" value=\"{Path}#orari\" />", body);
        Assert.Contains("name=\"raggio\" value=\"tutta\">Mostra tutta l’Umbria</button>", body);
        // Search engines get every showing, whatever the area.
        Assert.Contains("Cinema Castello", Between(body, "<script type=\"application/ld+json\">", "</script>"));

        Assert.DoesNotContain("film-outside", await PageAsync(Path, WholeRegion));
    }

    [Fact]
    public async Task AFilmThatIsOnlyOutOfTheArea_SaysSo()
    {
        string body = await PageAsync("/film/il-gatto-del-faro", "cp_city=Citt%C3%A0%20di%20Castello");

        Assert.Contains("<p class=\"state-title\">Nessuno spettacolo a Città di Castello e dintorni</p>", body);
        Assert.Contains("<p class=\"state-sub\">Il film è in programma in 1 cinema più lontano.</p>", body);
        Assert.Contains("\"@type\":\"ScreeningEvent\"", body);
    }

    [Fact]
    public async Task TheStructuredData_DescribeTheFilmAndItsShowingsOfTheDay()
    {
        string body = await PageAsync(Path, WholeRegion);

        Match script = Regex.Match(body, "<script type=\"application/ld\\+json\">(.*?)</script>", RegexOptions.Singleline);
        Assert.True(script.Success);
        using JsonDocument json = JsonDocument.Parse(script.Groups[1].Value);
        JsonElement[] graph = [.. json.RootElement.GetProperty("@graph").EnumerateArray()];
        Assert.Equal("Movie", graph[0].GetProperty("@type").GetString());
        Assert.Equal("PT100M", graph[0].GetProperty("duration").GetString());
        // All four showings of the day, whatever the filters, at the time of Rome.
        Assert.Equal(4, graph.Count(g => g.GetProperty("@type").GetString() == "ScreeningEvent"));
        Assert.Contains(graph, g => g.TryGetProperty("startDate", out JsonElement start) && start.GetString() == "2026-09-22T15:20:00+02:00");
    }

    [Fact]
    public async Task OtherFilmsOfTheDay_AreLinkedUnderTheShowtimes()
    {
        string body = await PageAsync(Path, WholeRegion);

        Assert.Contains("<a class=\"other-film\" href=\"/film/il-gatto-del-faro\">", body);
        Assert.Contains("<span class=\"other-film-title\">Il gatto del faro</span>", body);
    }

    [Fact]
    public async Task TheCanonicalLink_HasNoQuery()
    {
        await using TestSite site = await TestSite.StartAsync(settings: new Dictionary<string, string?>
        {
            ["CINEPOSTO_ALLOW_INDEXING"] = "true",
            ["CINEPOSTO_PUBLIC_BASE_URL"] = "https://cineposto.example",
        });

        (_, string body, _) = await site.GetAsync(Path + "?lingua=VO&tutti=1");

        Assert.Contains($"<link rel=\"canonical\" href=\"https://cineposto.example{Path}\" />", body);
        Assert.Contains("\"url\":\"https://cineposto.example/film/nebbia-sul-lago\"", body);
    }

    private static string Between(string body, string start, string end)
    {
        int from = body.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"Not found: {start}");
        int to = body.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        return body[from..(to < 0 ? body.Length : to)];
    }

    private async Task<string> PageAsync(string path, string? cookie = null)
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync(path, cookie);
        Assert.Equal(HttpStatusCode.OK, status);
        return body;
    }
}
