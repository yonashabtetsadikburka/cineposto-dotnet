using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Models;
using CinePosto.Scraper;

namespace CinePosto.Scraper.Tests;

public sealed class TrailerEnricherTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 3, 0, 0, TimeSpan.Zero);

    private static readonly TrailerLookup Found = new(BackdropLookupStatus.Found, "dQw4w9WgXcQ", "it");
    private static readonly TrailerLookup None = new(BackdropLookupStatus.NotFound);
    private static readonly TrailerLookup Failed = new(BackdropLookupStatus.Failed, FailureType: "HttpRequestException");
    private static readonly TrailerLookup Refused = new(BackdropLookupStatus.Refused, FailureType: "HttpRequestException");

    [Fact]
    public async Task Run_StoresATrailerAndANone_ButNoFailure()
    {
        (FakeStore store, FakeProvider provider, string output) = await RunAsync(Found, None, Failed, Found);

        // "None" is stored too: a trailer the catalogue no longer has is deleted.
        Assert.Equal([(1, "dQw4w9WgXcQ", "it"), (2, null, null), (4, "dQw4w9WgXcQ", "it")], store.Saved);
        Assert.Equal(4, provider.Asked.Count);
        Assert.Equal("trailers films=4 found=2 none=1 failed=1 last_failure=HttpRequestException", output.Trim());
    }

    [Fact]
    public async Task Run_StoresTheIdOfTheFilm_WithOrWithoutATrailer()
    {
        (FakeStore store, _, _) = await RunAsync(Found with { TmdbId = 11 }, None with { TmdbId = 22 }, None);

        Assert.Equal([11, 22, null], store.TmdbIds);
    }

    [Fact]
    public async Task Run_StoresTheSynopsisOfTheCatalogue_WithOrWithoutATrailer()
    {
        (FakeStore store, _, _) = await RunAsync(Found with { Overview = "Una trama." }, None with { Overview = "Un'altra trama." }, None);

        Assert.Equal(["Una trama.", "Un'altra trama.", null], store.Overviews);
    }

    [Fact]
    public async Task Run_AsksOnlyTheFilmsNotCheckedToday()
    {
        (FakeStore store, _, _) = await RunAsync(Found);

        Assert.Equal(Now - TrailerEnricher.CheckEvery, store.CheckedBefore);
        Assert.InRange(TrailerEnricher.CheckEvery, TimeSpan.FromHours(1), TimeSpan.FromHours(24));
    }

    [Fact]
    public async Task Run_StopsAtTheFirstRefusal()
    {
        (FakeStore store, FakeProvider provider, string output) = await RunAsync(Found, Refused, Found);

        Assert.Equal(2, provider.Asked.Count);
        Assert.Single(store.Saved);
        Assert.EndsWith("stopped=refused", output.Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_StopsAfterThreeFailuresInARow()
    {
        (_, FakeProvider provider, string output) = await RunAsync(Failed, Failed, Failed, Found);

        Assert.Equal(3, provider.Asked.Count);
        Assert.EndsWith("stopped=failures", output.Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public void MaxAge_IsWithinTheTermsOfYouTubeAndTmdb()
    {
        // YouTube asks for its data to be refreshed within 30 days; TMDB allows 6 months.
        Assert.InRange(TrailerEnricher.MaxAge, TimeSpan.FromDays(1), TimeSpan.FromDays(30));
    }

    private static async Task<(FakeStore Store, FakeProvider Provider, string Output)> RunAsync(params TrailerLookup[] lookups)
    {
        FakeStore store = new(lookups.Length);
        FakeProvider provider = new(lookups);
        using StringWriter output = new();
        await new TrailerEnricher(store, provider, new FixedClock(Now), output).RunAsync(CancellationToken.None);
        return (store, provider, output.ToString());
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeStore(int films) : ITrailerStore
    {
        public List<(int FilmId, string? Key, string? Language)> Saved { get; } = [];

        public List<int?> TmdbIds { get; } = [];

        public List<string?> Overviews { get; } = [];

        public DateTimeOffset? CheckedBefore { get; private set; }

        public Task<int> ExpireTrailersAsync(DateTimeOffset confirmedBefore, CancellationToken cancellationToken) => Task.FromResult(0);

        public Task<IReadOnlyList<Film>> GetFilmsToCheckTrailerAsync(DateTimeOffset checkedBefore, CancellationToken cancellationToken)
        {
            CheckedBefore = checkedBefore;
            return Task.FromResult<IReadOnlyList<Film>>(
                Enumerable.Range(1, films).Select(id => new Film { Id = id, Title = $"Film {id}", TitleNormalized = $"Film {id}" }).ToList());
        }

        public Task SaveTrailerAsync(int filmId, string? key, string? language, int? tmdbId, string? overview, DateTimeOffset checkedAt, CancellationToken cancellationToken)
        {
            Saved.Add((filmId, key, language));
            TmdbIds.Add(tmdbId);
            Overviews.Add(overview);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeProvider(TrailerLookup[] lookups) : ITrailerProvider
    {
        public List<string> Asked { get; } = [];

        public Task<TrailerLookup> FindAsync(string title, CancellationToken cancellationToken)
        {
            Asked.Add(title);
            return Task.FromResult(lookups[Asked.Count - 1]);
        }
    }
}
