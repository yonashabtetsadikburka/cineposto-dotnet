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
    public async Task TheHero_LinksTheTrailerOnTheFilmPage_OnlyForAFilmThatHasOne()
    {
        string body = await HomeAsync("/");

        // Nebbia sul Lago has a trailer, Il gatto del faro has none; no search on YouTube is offered any more.
        Assert.Single(Regex.Matches(body, "class=\"cta cta-ghost\""));
        Assert.Contains("<a class=\"cta cta-ghost\" href=\"/film/nebbia-sul-lago#trailer\">", body);
        Assert.DoesNotContain("youtube.com", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHero_IsTheFilmWithMostShowingsLeftInTheZone_WithItsCountdownAndNextTicket()
    {
        string body = await HomeAsync("/");

        Assert.Contains("<h1 class=\"hero-title\">Nebbia sul Lago</h1>", body);
        // Cinema Castello is 42 km from Perugia, outside the zone of 30 km.
        Assert.Contains("<p class=\"hero-meta\">Giallo, 100 minuti, in 1 cinema entro 30 km</p>", body);
        Assert.Matches(Sentence("hero-lead is-countdown", "Prossimo spettacolo tra 43 minuti, UCI Cinemas Perugia"), body);
        Assert.Contains("aria-label=\"15:20, italiano, 3D, Sala 1, prossimo spettacolo\"", body);
        Assert.Contains("class=\"ticket is-next\" href=\"/cinema/uci-perugia?giorno=2026-09-22#film-nebbia-sul-lago\"", body);
        // The second slide is drawn too, hidden until the script shows it; the script also shows the pause button.
        Assert.Contains("<article class=\"hero-slide\" data-slide-index=\"1\" hidden=\"hidden\" aria-roledescription=\"slide\" aria-label=\"Film in evidenza 2 di 2\">", body);
        Assert.Contains("<h2 class=\"hero-title\">Il gatto del faro</h2>", body);
        Assert.Contains("<button type=\"button\" class=\"hero-pause\" data-hero-pause aria-pressed=\"false\" aria-label=\"Ferma lo scorrimento dei film in evidenza\" hidden>", body);
    }

    [Fact]
    public async Task TheGrid_IsTheZone_WithItsFilters_AndLeadsToTheShowtimesOfTheFilm()
    {
        string body = await HomeAsync("/");
        string films = Section(body, "section-films");

        Assert.Contains("<h2 id=\"filmsTitle\">In sala oggi, martedì 22 settembre</h2>", films);
        Assert.Contains("<p class=\"section-sub\">A Perugia e dintorni, entro 30 km.</p>", films);
        // The key of the tickets says what it is; the time of the update is in the footer only.
        Assert.Contains("<p class=\"legend\"><strong class=\"legend-title\">Legenda:</strong>", films);
        Assert.DoesNotContain("Orari aggiornati", films);
        Assert.Contains("<p class=\"films-count\" aria-live=\"polite\">2 film entro 30 km da Perugia</p>", films);
        Assert.Contains("<input type=\"radio\" name=\"fascia\" value=\"\" checked=\"checked\" /><span>Tutto il giorno</span>", films);
        Assert.Contains("<input type=\"radio\" name=\"fascia\" value=\"pomeriggio\" /><span>Pomeriggio</span>", films);
        Assert.Contains("<input type=\"radio\" name=\"fascia\" value=\"sera\" /><span>Sera</span>", films);
        Assert.Contains("<input type=\"checkbox\" name=\"lingua\" value=\"VO\" /><span>Lingua originale</span>", films);
        Assert.Contains("<input type=\"checkbox\" name=\"genere\" value=\"Giallo\" /><span>Giallo</span>", films);
        Assert.Contains("<form method=\"get\" action=\"/#in-sala\" autocomplete=\"off\">", films);
        Assert.Contains("data-filters-apply>Mostra 2 film</button>", films);
        // The title of a card keeps two lines, cut by the style: the whole title is in the title attribute.
        Assert.Contains("<h3 class=\"film-title\"><a href=\"/film/nebbia-sul-lago\" title=\"Nebbia sul Lago\">Nebbia sul Lago</a></h3>", films);
        Assert.Contains("<span class=\"footer-updated\">Orari aggiornati oggi alle 03:00 dai siti dei cinema.</span>", body);
        Assert.Contains("class=\"ticket is-next\" href=\"/film/nebbia-sul-lago#orari\"", films);
        // A time that has started is not in the grid, nor is the showing of Cinema Castello, out of the zone.
        Assert.DoesNotContain("data-time=\"14:10\"", films);
        Assert.DoesNotContain("data-time=\"18:00\"", films);
        Assert.Contains("<a class=\"text-link\" href=\"/film\">Tutti i 2 film a Perugia e dintorni</a>", films);
        // Two films only: no link to more under the grid.
        Assert.DoesNotContain("class=\"section-more\"", films);
    }

    [Fact]
    public async Task TheEvening_KeepsOnlyTheTimesFrom18_AndTheDaysKeepIt()
    {
        string body = await HomeAsync("/?fascia=sera");
        string films = Section(body, "section-films");

        Assert.Contains("name=\"fascia\" value=\"sera\" checked=\"checked\" />", films);
        Assert.Contains("<a class=\"filter-chip\" href=\"/#in-sala\" aria-label=\"Rimuovi il filtro Sera\">", films);
        Assert.Contains("<p class=\"films-count\" aria-live=\"polite\">1 film entro 30 km da Perugia</p>", films);
        Assert.Contains("data-time=\"21:00\"", films);
        Assert.DoesNotContain("data-time=\"15:20\"", films);
        Assert.DoesNotContain("Il gatto del faro</a>", films);
        Assert.Contains("href=\"/?giorno=2026-09-23&amp;fascia=sera\"", body);
    }

    [Fact]
    public async Task TheFilters_AreCombinedInTheAddress_AndEachCanBeRemoved()
    {
        string films = Section(await HomeAsync("/?fascia=sera&lingua=VO&genere=giallo&genere=Western", "cp_radius=tutta"), "section-films");

        // The showing of 18:00 at Cinema Castello. An unknown genre is dropped.
        Assert.Contains("data-time=\"18:00\"", films);
        Assert.Contains("aria-hidden=\"true\">3</span><span class=\"sr-only\">, 3 attivi</span>", films);
        Assert.Contains("href=\"/?lingua=VO&amp;genere=Giallo#in-sala\" aria-label=\"Rimuovi il filtro Sera\"", films);
        Assert.Contains("href=\"/?fascia=sera&amp;genere=Giallo#in-sala\" aria-label=\"Rimuovi il filtro Lingua originale\"", films);
        Assert.Contains("href=\"/?fascia=sera&amp;lingua=VO#in-sala\" aria-label=\"Rimuovi il filtro Giallo\"", films);
        Assert.DoesNotContain("Western", films);
    }

    [Theory]
    [InlineData("/?lingua=VO")]
    // The address of before, when the language was one of the values of "fascia".
    [InlineData("/?fascia=originale")]
    public async Task FiltersWithoutFilms_CanBeCleared(string path)
    {
        string films = Section(await HomeAsync(path), "section-films");

        Assert.Contains("<p class=\"films-count\" aria-live=\"polite\">0 film entro 30 km da Perugia</p>", films);
        Assert.Contains("Nessun film con questi filtri", films);
        Assert.Contains("<a class=\"btn\" href=\"/#in-sala\">Azzera i filtri</a>", films);
        Assert.DoesNotContain("class=\"film-grid\"", films);
    }

    [Fact]
    public async Task AnUnknownTimeOfDay_IsTheWholeDay()
    {
        string films = Section(await HomeAsync("/?fascia=notte"), "section-films");

        Assert.Contains("name=\"fascia\" value=\"\" checked=\"checked\"", films);
        Assert.DoesNotContain("class=\"filter-chip\"", films);
        Assert.Contains(">2 film entro 30 km da Perugia</p>", films);
    }

    [Fact]
    public async Task StartingSoon_HasTheShowingsOfTheNextTwoHoursNearby_WithAGoldCountdown()
    {
        string soon = Section(await HomeAsync("/"), "section-soon");

        Assert.Contains("<h2 id=\"soonTitle\">Tra poco vicino a te</h2>", soon);
        Assert.Contains("<p class=\"section-sub\">Spettacoli che iniziano nelle prossime 2 ore, entro 15 km da Perugia.</p>", soon);
        Assert.Contains("<p class=\"soon-countdown\" data-soon=\"15:20\">Tra 43 minuti</p>", soon);
        Assert.Contains("<p class=\"soon-countdown\" data-soon=\"16:00\">Tra 83 minuti</p>", soon);
        Assert.True(soon.IndexOf("data-soon=\"15:20\"", StringComparison.Ordinal) < soon.IndexOf("data-soon=\"16:00\"", StringComparison.Ordinal));
        Assert.Contains("<p class=\"film-meta\">UCI Cinemas Perugia, nella tua città</p>", soon);
        Assert.Contains("class=\"ticket is-next\" href=\"/cinema/uci-perugia?giorno=2026-09-22#film-il-gatto-del-faro\"", soon);
    }

    [Fact]
    public async Task StartingSoon_IsOnlyToday_AndOnlyWithSomethingSoon()
    {
        Assert.DoesNotContain("section-soon", await HomeAsync("/?giorno=2026-09-24"));
        // From Città di Castello the only cinema within 15 km starts at 18:00, more than two hours away.
        Assert.DoesNotContain("section-soon", await HomeAsync("/", "cp_city=Citt%C3%A0%20di%20Castello"));
    }

    [Fact]
    public async Task TheNearestCinemas_HaveWhatTheyShowToday_AndAFollowButton()
    {
        string nearby = Section(await HomeAsync("/", "cp_radius=50"), "section-nearby");
        Assert.DoesNotContain("Cinema Castello", Section(await HomeAsync("/"), "section-nearby"));

        Assert.Contains("<h2 id=\"nearbyTitle\">Cinema vicino a te</h2>", nearby);
        Assert.Contains("<a class=\"text-link\" href=\"/cinema\">Vedi tutti i cinema</a>", nearby);
        Assert.True(nearby.IndexOf("UCI Cinemas Perugia</a></h3>", StringComparison.Ordinal) < nearby.IndexOf("Cinema Castello</a></h3>", StringComparison.Ordinal));
        Assert.Contains("<p class=\"film-cinema-sub\">Perugia, nella tua città</p>", nearby);
        Assert.Contains("<p class=\"film-cinema-sub\">Città di Castello, a 42 km</p>", nearby);
        Assert.Contains("<p class=\"cinema-tile-today\">Oggi 2 film, il prossimo alle 15:20</p>", nearby);
        Assert.Contains("<input type=\"hidden\" name=\"ritorno\" value=\"/#cinema-vicini\" />", nearby);
        Assert.Contains("<p class=\"section-sub\">I più vicini a Perugia. Con Segui un cinema resta in cima a questa lista, senza bisogno di un account.</p>", nearby);
        Assert.DoesNotContain("follow-note", nearby);
        Assert.Contains("<a class=\"btn nearby-action\" href=\"/cinema/uci-perugia\">Programmazione<span class=\"sr-only\">: UCI Cinemas Perugia</span></a>", nearby);
        Assert.Matches(new Regex("name=\"segui\" value=\"uci-perugia\" aria-pressed=\"false\" aria-label=\"Segui UCI Cinemas Perugia\"><svg [^>]*fill=\"none\"[^>]*>.*?</svg>Segui</button>"), nearby);
    }

    [Fact]
    public async Task AFollowedCinema_ComesFirst_AndCanBeUnfollowed()
    {
        string nearby = Section(await HomeAsync("/", "cp_follow=cinema-castello"), "section-nearby");

        Assert.True(nearby.IndexOf("Cinema Castello</a></h3>", StringComparison.Ordinal) < nearby.IndexOf("UCI Cinemas Perugia</a></h3>", StringComparison.Ordinal));
        Assert.Matches(new Regex("name=\"nonseguire\" value=\"cinema-castello\" aria-pressed=\"true\" aria-label=\"Segui Cinema Castello\"><svg [^>]*fill=\"currentColor\"[^>]*>.*?</svg>Seguito</button>"), nearby);
        Assert.Contains("<p class=\"follow-note\">Stai seguendo 1 cinema. Lo trovi sempre per primo in questa lista.</p>", nearby);
        Assert.Contains("name=\"segui\" value=\"uci-perugia\" aria-pressed=\"false\" aria-label=\"Segui UCI Cinemas Perugia\">", nearby);
    }

    [Fact]
    public async Task OnAnotherDay_TheNearestCinemasSayHowManyFilmsTheyHave()
    {
        string nearby = Section(await HomeAsync("/?giorno=2026-09-23"), "section-nearby");

        Assert.Contains("Nessuna proiezione il 23 set.", nearby);
    }

    [Fact]
    public async Task TheProgrammeByCinema_IsGone()
    {
        string body = await HomeAsync("/");

        Assert.DoesNotContain("section-cinemas", body);
        Assert.DoesNotContain("Programmazione per cinema", body);
        Assert.DoesNotContain("name=\"citta\" value=\"tutti\"", body);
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
        // Without films in the zone there is nothing to filter.
        Assert.DoesNotContain("filter-button", body);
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
    public async Task AChosenCity_IsTheZone_AndTheHeroTakesItsCinema()
    {
        // Città di Castello: its cinema is the only one within 30 km, so the hero starts with it, although UCI starts
        // first. The cookie is sent as the server writes it, escaped.
        string body = await HomeAsync("/", "cp_city=Citt%C3%A0%20di%20Castello");

        Assert.Contains("<span class=\"city-name\">Città di Castello</span>", body);
        Assert.Matches(Sentence("hero-lead", "Prossimo spettacolo alle 18:00, Cinema Castello"), body);
        Assert.Contains("<p class=\"section-sub\">A Città di Castello e dintorni, entro 30 km.</p>", body);
        Assert.Contains("<p class=\"film-cinema-sub\">Città di Castello, nella tua città</p>", body);
        Assert.DoesNotContain("Perugia, a 42 km", body);
    }

    [Fact]
    public async Task TheWholeRegion_HasEveryCinema_AndSaysSo()
    {
        string body = await HomeAsync("/", "cp_radius=tutta");
        string films = Section(body, "section-films");

        Assert.Contains("<p class=\"hero-meta\">Giallo, 100 minuti, in 2 cinema in Umbria</p>", body);
        Assert.Contains("<p class=\"section-sub\">In tutta l’Umbria.</p>", films);
        Assert.Contains("<p class=\"films-count\" aria-live=\"polite\">2 film in tutta l’Umbria</p>", films);
        Assert.Contains(">Tutti i 2 film in tutta l’Umbria</a>", films);
        Assert.Contains("data-time=\"18:00\"", films);
        Assert.Contains("<p class=\"film-cinema-sub\">Città di Castello, a 42 km</p>", Section(body, "section-nearby"));
    }

    [Fact]
    public async Task OnAnotherDay_EveryTimeIsATicket_AndNothingCountsDown()
    {
        // Late on the 21st the times of the 22nd have not started, whatever their hour.
        await using TestSite site = await TestSite.StartAsync(now: new DateTimeOffset(2026, 9, 21, 20, 0, 0, TimeSpan.Zero));

        (_, string body, _) = await site.GetAsync("/?giorno=2026-09-22");

        string films = Section(body, "section-films");
        Assert.Contains("data-time=\"15:20\"", films);
        Assert.DoesNotContain("section-soon", body);
        Assert.Matches(Sentence("hero-lead", "Primo spettacolo alle 14:10, UCI Cinemas Perugia"), body);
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
        Assert.Contains("<p class=\"section-sub\">In and around Perugia, within 30 km.</p>", body);
        Assert.Contains("<p class=\"soon-countdown\" data-soon=\"15:20\">In 43 minutes</p>", body);
        Assert.Contains("aria-label=\"Follow UCI Cinemas Perugia\">", body);
    }

    private static string Section(string body, string className)
    {
        int from = body.IndexOf($"<section class=\"container {className}\"", StringComparison.Ordinal);
        Assert.True(from >= 0, $"The section {className} is not in the page.");
        return body[from..body.IndexOf("</section>", from, StringComparison.Ordinal)];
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
