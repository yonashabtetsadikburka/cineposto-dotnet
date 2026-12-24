using System.Net;
using CinePosto.Connectors.Tmdb;
using CinePosto.Domain.Models;

namespace CinePosto.Connectors.Tests.Tmdb;

/// <summary>
/// The trailer lookup is not in the legacy code: its answers are synthetic and the expected values follow the rules of
/// <see cref="TmdbTrailerProvider"/>. No request reaches the network.
/// </summary>
public class TmdbTrailerProviderTests
{
    private const string Token = "placeholder-not-a-token";

    private static TmdbOptions NoDelay => new() { RequestDelay = TimeSpan.Zero };

    private static string Search => NoDelay.SearchUrl("Titolo");

    private static string Videos => NoDelay.VideosUrl("42");

    private static string Video(string key, string language = "it", string type = "Trailer", bool official = true, string site = "YouTube") =>
        $$"""{"key": "{{key}}", "iso_639_1": "{{language}}", "type": "{{type}}", "official": {{(official ? "true" : "false")}}, "site": "{{site}}"}""";

    [Fact]
    public async Task FindAsync_AsksTheVideosOfTheFirstUsableResult_InItalianAndEnglish()
    {
        FakeHandler handler = new(new Dictionary<string, (int, string)>
        {
            [Search] = (200, """{"results": [{"title": "senza id"}, {"id": 42, "backdrop_path": "/a.jpg"}, {"id": 7}]}"""),
            [Videos] = (200, $$"""{"results": [{{Video("AAAAAAAAAAA")}}]}"""),
        });

        TrailerLookup lookup = await FindAsync(handler);

        Assert.Equal(new TrailerLookup(BackdropLookupStatus.Found, "AAAAAAAAAAA", "it", TmdbId: 42), lookup);
        Assert.Equal(Videos, handler.Requests[^1].RequestUri!.AbsoluteUri);
        Assert.Contains("include_video_language=it,en", Videos, StringComparison.Ordinal);
        Assert.All(handler.Requests, r => Assert.Equal("Bearer", r.Headers.Authorization?.Scheme));
    }

    [Fact]
    public async Task FindAsync_PrefersItalian_ThenATrailer_ThenAnOfficialOne_ThenTheOrderOfTheList()
    {
        string videos = string.Join(", ",
            Video("EnTrailer01", language: "en"),
            Video("ItTeaser001", type: "Teaser"),
            Video("ItTrailerNo", official: false),
            Video("ItTrailer01"),
            Video("ItTrailer02"));

        TrailerLookup lookup = await FindAsync(Answers($$"""{"results": [{{videos}}]}"""));

        Assert.Equal("ItTrailer01", lookup.Key);
    }

    [Fact]
    public async Task FindAsync_WithoutAnItalianOne_TakesTheEnglishOne()
    {
        string videos = string.Join(", ", Video("FrTrailer01", language: "fr"), Video("EnTeaser001", language: "en", type: "Teaser"));

        TrailerLookup lookup = await FindAsync(Answers($$"""{"results": [{{videos}}]}"""));

        Assert.Equal(new TrailerLookup(BackdropLookupStatus.Found, "EnTeaser001", "en", TmdbId: 42), lookup);
    }

    [Theory]
    // Not on YouTube, not a trailer or teaser, a key that is not a YouTube id, another language.
    [InlineData("""{"key": "AAAAAAAAAAA", "iso_639_1": "it", "type": "Trailer", "site": "Vimeo"}""")]
    [InlineData("""{"key": "AAAAAAAAAAA", "iso_639_1": "it", "type": "Featurette", "site": "YouTube"}""")]
    [InlineData("""{"key": "AAAA\"><x", "iso_639_1": "it", "type": "Trailer", "site": "YouTube"}""")]
    [InlineData("""{"key": "AAAAAAAAAA", "iso_639_1": "it", "type": "Trailer", "site": "YouTube"}""")]
    [InlineData("""{"key": 12345678901, "iso_639_1": "it", "type": "Trailer", "site": "YouTube"}""")]
    [InlineData("""{"key": "AAAAAAAAAAA", "iso_639_1": "de", "type": "Trailer", "site": "YouTube"}""")]
    [InlineData("\"testo\"")]
    public async Task FindAsync_KeepsOnlyAYouTubeTrailerWithAValidId(string video)
    {
        TrailerLookup lookup = await FindAsync(Answers($$"""{"results": [{{video}}]}"""));

        // The film was found: its id comes without a trailer.
        Assert.Equal(new TrailerLookup(BackdropLookupStatus.NotFound, TmdbId: 42), lookup);
    }

    [Fact]
    public async Task FindAsync_GivesTheSynopsisOfTheFilmFound_FromTheSameSearch()
    {
        FakeHandler handler = new(new Dictionary<string, (int, string)>
        {
            [Search] = (200, """{"results": [{"id": 42, "overview": "  Una trama inventata per i test.  "}, {"id": 7, "overview": "Un altro film."}]}"""),
            [Videos] = (200, """{"results": []}"""),
        });

        TrailerLookup lookup = await FindAsync(handler);

        Assert.Equal(new TrailerLookup(BackdropLookupStatus.NotFound, TmdbId: 42, Overview: "Una trama inventata per i test."), lookup);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData("""{"id": 42}""")]
    [InlineData("""{"id": 42, "overview": ""}""")]
    [InlineData("""{"id": 42, "overview": "   "}""")]
    [InlineData("""{"id": 42, "overview": null}""")]
    [InlineData("""{"id": 42, "overview": 3}""")]
    public async Task FindAsync_AFilmWithoutASynopsis_HasNone(string result)
    {
        FakeHandler handler = new(new Dictionary<string, (int, string)>
        {
            [Search] = (200, $$"""{"results": [{{result}}]}"""),
            [Videos] = (200, """{"results": []}"""),
        });

        TrailerLookup lookup = await FindAsync(handler);

        Assert.Equal(42, lookup.TmdbId);
        Assert.Null(lookup.Overview);
    }

    [Theory]
    [InlineData("""{"results": []}""")]
    [InlineData("""{"id": 42}""")]
    [InlineData("""{"results": null}""")]
    [InlineData("[]")]
    public async Task FindAsync_AFilmWithoutVideos_HasNoTrailer(string answer)
    {
        TrailerLookup lookup = await FindAsync(Answers(answer));

        Assert.Equal(BackdropLookupStatus.NotFound, lookup.Status);
        Assert.Equal(42, lookup.TmdbId);
    }

    [Theory]
    [InlineData("""{"results": [{"id": 0}]}""")]
    [InlineData("""{"results": [{"id": -3}]}""")]
    [InlineData("""{"results": [{"id": 4294967296}]}""")]
    [InlineData("""{"results": [{"id": 4.5}]}""")]
    public async Task FindAsync_AnIdThatIsNotAPositiveWholeNumber_IsNoFilm(string search)
    {
        FakeHandler handler = new(new Dictionary<string, (int, string)> { [Search] = (200, search) });

        Assert.Equal(new TrailerLookup(BackdropLookupStatus.NotFound), await FindAsync(handler));
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("""{"results": []}""")]
    [InlineData("""{"results": [{"title": "senza id né immagine"}]}""")]
    [InlineData("""{"results": [{"backdrop_path": "/a.jpg"}]}""")]
    [InlineData("""{"results": [{"id": "42"}]}""")]
    [InlineData("""{"total_results": 0}""")]
    public async Task FindAsync_ASearchWithoutAFilm_HasNoTrailer_AndAsksNoVideos(string search)
    {
        FakeHandler handler = new(new Dictionary<string, (int, string)> { [Search] = (200, search) });

        Assert.Equal(new TrailerLookup(BackdropLookupStatus.NotFound), await FindAsync(handler));
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task FindAsync_ABlankTitle_AsksNothing(string title)
    {
        FakeHandler handler = new(new Dictionary<string, (int, string)>());
        using HttpClient http = new(handler);

        TrailerLookup lookup = await new TmdbTrailerProvider(http, Token, NoDelay).FindAsync(title, CancellationToken.None);

        Assert.Equal(BackdropLookupStatus.NotFound, lookup.Status);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(401, BackdropLookupStatus.Refused)]
    [InlineData(429, BackdropLookupStatus.Refused)]
    [InlineData(503, BackdropLookupStatus.Failed)]
    public async Task FindAsync_AFailedRequest_IsReported_WithoutTheToken(int status, BackdropLookupStatus expected)
    {
        FakeHandler search = new(new Dictionary<string, (int, string)> { [Search] = (status, "{}") });
        FakeHandler videos = new(new Dictionary<string, (int, string)>
        {
            [Search] = (200, """{"results": [{"id": 42}]}"""),
            [Videos] = (status, "{}"),
        });

        foreach (FakeHandler handler in new[] { search, videos })
        {
            TrailerLookup lookup = await FindAsync(handler);
            Assert.Equal(expected, lookup.Status);
            Assert.Null(lookup.Key);
            Assert.DoesNotContain(Token, lookup.ToString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("non è json")]
    [InlineData("""{"results": "abc"}""")]
    [InlineData("""{"results": ["abc"]}""")]
    public async Task FindAsync_ASearchThatCannotBeRead_Fails(string search)
    {
        FakeHandler handler = new(new Dictionary<string, (int, string)> { [Search] = (200, search) });

        Assert.Equal(BackdropLookupStatus.Failed, (await FindAsync(handler)).Status);
    }

    [Fact]
    public async Task FindAsync_DoesNotPutTheTokenOnTheSharedClient()
    {
        FakeHandler handler = new(new Dictionary<string, (int, string)>());
        using HttpClient http = new(handler);

        await new TmdbTrailerProvider(http, Token, NoDelay).FindAsync("Titolo", CancellationToken.None);

        Assert.Null(http.DefaultRequestHeaders.Authorization);
    }

    private static FakeHandler Answers(string videos) => new(new Dictionary<string, (int, string)>
    {
        [Search] = (200, """{"results": [{"id": 42}]}"""),
        [Videos] = (200, videos),
    });

    private static async Task<TrailerLookup> FindAsync(FakeHandler handler)
    {
        using HttpClient http = new(handler);
        return await new TmdbTrailerProvider(http, Token, NoDelay).FindAsync("Titolo", CancellationToken.None);
    }

    private sealed class FakeHandler(Dictionary<string, (int Status, string Body)> responses) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(responses.TryGetValue(request.RequestUri!.AbsoluteUri, out (int Status, string Body) response)
                ? new HttpResponseMessage((HttpStatusCode)response.Status) { Content = new StringContent(response.Body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
