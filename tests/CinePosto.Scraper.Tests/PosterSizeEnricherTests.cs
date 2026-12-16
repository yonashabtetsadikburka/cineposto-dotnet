using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Images;
using CinePosto.Domain.Models;
using CinePosto.Scraper;

namespace CinePosto.Scraper.Tests;

public sealed class PosterSizeEnricherTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Measure_StoresTheSizesAndTheUnreadableImages_ButNotTheFailures()
    {
        FakeStore store = new(known: ["https://a.example.test/known.jpg"]);
        FakeReader reader = new(new()
        {
            ["https://a.example.test/poster.jpg"] = new(ImageSizeLookupStatus.Found, new ImageSize(1000, 1500)),
            ["https://a.example.test/page.html"] = new(ImageSizeLookupStatus.Unreadable),
            ["https://b.example.test/down.jpg"] = new(ImageSizeLookupStatus.Failed, FailureType: "HttpRequestException"),
        });
        PosterSizeEnricher posters = new(store, reader, new FixedClock(Now));

        await posters.MeasureAsync(
            ResultOf("https://a.example.test/poster.jpg", "https://a.example.test/known.jpg", null, "https://a.example.test/page.html",
                "https://b.example.test/down.jpg", "https://a.example.test/poster.jpg"),
            CancellationToken.None);

        Assert.Equal(["https://a.example.test/poster.jpg", "https://a.example.test/page.html", "https://b.example.test/down.jpg"], reader.Asked);
        Assert.Equal(
            [("https://a.example.test/poster.jpg", new ImageSize(1000, 1500)), ("https://a.example.test/page.html", (ImageSize?)null)],
            store.Saved.Select(s => (s.Url, s.Size)));
        Assert.All(store.Saved, s => Assert.Equal(Now, s.CheckedAt));
        Assert.Equal(Now - PosterSizeEnricher.UnreadableRetryAfter, store.UnreadableBefore);
        Assert.Equal("posters measured=1 unreadable=1 failed=1 last_failure=HttpRequestException", posters.Summary);
    }

    [Fact]
    public async Task Measure_ASiteThatRefuses_IsNotAskedAgainInTheRun()
    {
        FakeReader reader = new(new()
        {
            ["https://a.example.test/1.jpg"] = new(ImageSizeLookupStatus.Refused, FailureType: "HTTP 403"),
            ["https://b.example.test/3.jpg"] = new(ImageSizeLookupStatus.Found, new ImageSize(300, 450)),
        });
        PosterSizeEnricher posters = new(new FakeStore([]), reader, new FixedClock(Now));

        await posters.MeasureAsync(ResultOf("https://a.example.test/1.jpg", "https://A.example.test/2.jpg"), CancellationToken.None);
        await posters.MeasureAsync(ResultOf("https://a.example.test/4.jpg", "https://b.example.test/3.jpg"), CancellationToken.None);

        Assert.Equal(["https://a.example.test/1.jpg", "https://b.example.test/3.jpg"], reader.Asked);
        Assert.Equal("posters measured=1 unreadable=0 failed=1 last_failure=HTTP 403", posters.Summary);
    }

    [Fact]
    public async Task Measure_AResultWithoutPosters_AsksNothing()
    {
        FakeReader reader = new([]);
        PosterSizeEnricher posters = new(new FakeStore([]), reader, new FixedClock(Now));

        await posters.MeasureAsync(ResultOf(null, null), CancellationToken.None);
        await posters.MeasureAsync(new ScrapeResult(), CancellationToken.None);

        Assert.Empty(reader.Asked);
        Assert.Equal("posters measured=0 unreadable=0 failed=0", posters.Summary);
    }

    private static ScrapeResult ResultOf(params string?[] posters) => new()
    {
        Films = [.. posters.Select((poster, i) => new ScrapedFilm { Title = $"Film {i}", TitleNormalized = $"Film {i}", Poster = poster })],
    };

    private sealed class FakeStore(string[] known) : IPosterSizeStore
    {
        public List<(string Url, ImageSize? Size, DateTimeOffset CheckedAt)> Saved { get; } = [];

        public DateTimeOffset? UnreadableBefore { get; private set; }

        public Task<IReadOnlyList<string>> GetPostersToMeasureAsync(IEnumerable<string> urls, DateTimeOffset unreadableBefore, CancellationToken cancellationToken)
        {
            UnreadableBefore = unreadableBefore;
            return Task.FromResult<IReadOnlyList<string>>([.. urls.Distinct().Except(known).Except(Saved.Select(s => s.Url))]);
        }

        public Task SavePosterSizeAsync(string url, ImageSize? size, DateTimeOffset checkedAt, CancellationToken cancellationToken)
        {
            Saved.Add((url, size, checkedAt));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeReader(Dictionary<string, ImageSizeLookup> lookups) : IImageSizeReader
    {
        public List<string> Asked { get; } = [];

        public Task<ImageSizeLookup> ReadAsync(string url, CancellationToken cancellationToken)
        {
            Asked.Add(url);
            return Task.FromResult(lookups.GetValueOrDefault(url, new ImageSizeLookup(ImageSizeLookupStatus.Unreadable)));
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
