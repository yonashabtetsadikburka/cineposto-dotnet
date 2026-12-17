using System.Net;

namespace CinePosto.Web.Tests.Cinemas;

/// <summary>
/// A cinema whose showtimes are not collected (The Space Corciano in the fake Api): every page lists it, says where its
/// showtimes are and links to its website.
/// </summary>
public sealed class ListedCinemaTests(ListedCinemaTests.ListedSite fixture) : IClassFixture<ListedCinemaTests.ListedSite>
{
    private const string Site = "href=\"https://www.thespacecinema.it\" target=\"_blank\" rel=\"noopener\"";

    [Fact]
    public async Task TheList_LinksToItsWebsite_AndOnlyForThatCinema()
    {
        string body = await PageAsync("/cinema");
        string tile = Between(body, "<a href=\"/cinema/the-space-corciano\">", "</article>");

        Assert.Contains("<p class=\"cinema-tile-today\">Orari non disponibili qui, vedi il sito del cinema</p>", tile);
        Assert.Contains($"<a class=\"btn\" {Site}>Sito del cinema<span class=\"sr-only\">: The Space Cinema Corciano</span></a>", tile);
        Assert.DoesNotContain("Programmazione", tile);
        Assert.Contains("cinema=the-space-corciano", tile);

        string uci = Between(body, "<a href=\"/cinema/uci-perugia\">", "</article>");
        Assert.Contains("Programmazione", uci);
        Assert.DoesNotContain("Sito del cinema", uci);
    }

    [Fact]
    public async Task TheMap_HasItsPin_AndItsCardLinksToItsWebsite()
    {
        string body = await PageAsync("/cinema?vista=mappa");
        string row = Between(body, "data-cinema=\"the-space-corciano\"", "</li>");

        Assert.Contains("data-lat=\"43.09\"", row);
        Assert.Contains("Orari non disponibili qui, vedi il sito del cinema", row);
        Assert.Contains(Site, row);
        Assert.DoesNotContain("is-next", row);
    }

    [Fact]
    public async Task TheHome_SaysWhereItsShowtimesAre_InsteadOfNothingScheduled()
    {
        string body = await PageAsync("/");
        string card = Between(body, "The Space Cinema Corciano</a></h3>", "</article>");

        Assert.Contains("<p class=\"cinema-tile-elsewhere\">Gli orari di questo cinema non sono disponibili qui. Li trovi sul suo sito.</p>", card);
        Assert.Contains($"{Site}>Sito del cinema<svg", card);
        Assert.Contains("<span class=\"sr-only\">: The Space Cinema Corciano, si apre in una nuova scheda</span>", card);
        Assert.DoesNotContain("Programmazione", card);
        Assert.DoesNotContain("Nessuna proiezione", card);
        Assert.DoesNotContain("Oggi", card);
    }

    [Fact]
    public async Task ItsPage_DoesNotPromiseShowtimes_AndTodayLeavesItOut()
    {
        string page = await PageAsync("/cinema/the-space-corciano");
        Assert.Contains("The Space Cinema Corciano, Corciano: indirizzo, posizione e sito del cinema.", page);
        Assert.Contains("<p class=\"state-title\">Orari non disponibili qui, vedi il sito del cinema</p>", page);
        Assert.Contains($"{Site}>Sito del cinema</a>", page);

        string today = await PageAsync("/cinema?oggi=1");
        Assert.DoesNotContain("the-space-corciano", today);
        Assert.Contains("uci-perugia", today);
    }

    private static string Between(string body, string start, string end)
    {
        int from = body.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"'{start}' is not in the page.");
        return body[from..body.IndexOf(end, from, StringComparison.Ordinal)];
    }

    private async Task<string> PageAsync(string path)
    {
        (HttpStatusCode status, string body, _) = await fixture.Value.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, status);
        return body;
    }

    /// <summary>The site with the listed cinema, shared by the tests of this class.</summary>
    public sealed class ListedSite : IAsyncLifetime
    {
        public TestSite Value { get; private set; } = null!;

        public async Task InitializeAsync() => Value = await TestSite.StartAsync(listedOnly: true);

        public async Task DisposeAsync() => await Value.DisposeAsync();
    }
}
