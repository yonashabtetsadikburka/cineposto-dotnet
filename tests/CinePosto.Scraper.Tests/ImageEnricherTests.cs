using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Images;
using CinePosto.Scraper;

namespace CinePosto.Scraper.Tests;

public sealed class ImageEnricherTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 3, 0, 0, TimeSpan.Zero);

    private static readonly StoredImage Image = new(new string('a', 64), "image/jpeg", [0xFF, 0xD8]);

    [Fact]
    public async Task Run_KeepsTheImages_NotesTheUnreadable_AndSkipsTheFailures()
    {
        (FakeStore store, FakeDownloader downloader, string output) = await RunAsync(
            ("https://a.example.test/1.jpg", Found()),
            ("https://a.example.test/2.jpg", new ImageDownload(ImageDownloadStatus.Unreadable)),
            ("https://b.example.test/3.jpg", new ImageDownload(ImageDownloadStatus.Failed, FailureType: "HttpRequestException")),
            ("https://b.example.test/4.jpg", Found()));

        // A failure is not stored: the image is asked again in the next run.
        Assert.Equal([("https://a.example.test/1.jpg", true), ("https://a.example.test/2.jpg", false), ("https://b.example.test/4.jpg", true)], store.Saved);
        Assert.Equal(4, downloader.Asked.Count);
        Assert.Equal("images kept=2 unreadable=1 failed=1 excluded=0 purged=3 last_failure=HttpRequestException", output.Trim());
    }

    [Fact]
    public async Task Run_PurgesBeforeItDownloads_WithTheAgesOfTheRules()
    {
        (FakeStore store, _, _) = await RunAsync(("https://a.example.test/1.jpg", Found()));

        Assert.Equal(["purge", "list", "save"], store.Calls);
        Assert.Equal(Now - ImageEnricher.MaxAge, store.KeptBefore);
        Assert.Equal((Now - ImageEnricher.RefreshAfter, Now - ImageEnricher.UnreadableRetryAfter), store.Asked);

        // The terms of TMDB allow no cache longer than six months.
        Assert.True(ImageEnricher.MaxAge <= TimeSpan.FromDays(183));
        Assert.True(ImageEnricher.RefreshAfter < ImageEnricher.MaxAge);
    }

    [Fact]
    public async Task Run_ASiteThatRefuses_IsNotAskedAgain()
    {
        (FakeStore store, FakeDownloader downloader, _) = await RunAsync(
            ("https://a.example.test/1.jpg", new ImageDownload(ImageDownloadStatus.Refused, FailureType: "HTTP 403")),
            ("https://A.example.test/2.jpg", Found()),
            ("https://b.example.test/3.jpg", Found()));

        Assert.Equal(["https://a.example.test/1.jpg", "https://b.example.test/3.jpg"], downloader.Asked);
        Assert.Equal([("https://b.example.test/3.jpg", true)], store.Saved);
    }

    [Fact]
    public async Task Run_NeverDownloadsTheImagesOfTheFactsOnlySources()
    {
        (FakeStore store, FakeDownloader downloader, string output) = await RunAsync(
            ConnectorRegistry.FactsOnlyImageSources,
            ("https://www.thespacecinema.it/-/media/tsc/film/nebbia.jpg", Found()),
            ("https://storage.googleapis.com/uci-infrastructure-bucket/Common/nebbia.jpg", Found()),
            ("https://image.tmdb.org/t/p/w500/nebbia.jpg", Found()));

        Assert.Equal(["https://image.tmdb.org/t/p/w500/nebbia.jpg"], downloader.Asked);
        Assert.Single(store.Saved);
        Assert.Contains(" excluded=2 ", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://www.thespacecinema.it/-/media/x.jpg", true)]
    [InlineData("https://thespacecinema.it/x.jpg", true)]
    [InlineData("http://WWW.THESPACECINEMA.IT/x.jpg", true)]
    [InlineData("https://www.ucicinemas.it/media/x.jpg", true)]
    [InlineData("https://storage.googleapis.com/uci-infrastructure-bucket/Common/x.jpg", true)]
    [InlineData("https://storage.googleapis.com/another-bucket/x.jpg", false)]
    [InlineData("https://www.cinemap.it/locandine/x.jpg", true)]
    [InlineData("https://thespacecinema.it.example.test/x.jpg", false)]
    [InlineData("https://www.cinemaclarici.it/x.jpg", false)]
    [InlineData("not an address", false)]
    public void IsUnder_MatchesTheSiteAndThePath(string url, bool under)
    {
        Assert.Equal(under, ImageEnricher.IsUnder(url, ConnectorRegistry.FactsOnlyImageSources));
    }

    private static ImageDownload Found() => new(ImageDownloadStatus.Found, Image);

    private static Task<(FakeStore, FakeDownloader, string)> RunAsync(params (string Url, ImageDownload Download)[] images) =>
        RunAsync([], images);

    private static async Task<(FakeStore, FakeDownloader, string)> RunAsync(IReadOnlyList<Uri> excluded, params (string Url, ImageDownload Download)[] images)
    {
        FakeStore store = new([.. images.Select(i => i.Url)]);
        FakeDownloader downloader = new(images.ToDictionary(i => i.Url, i => i.Download));
        using StringWriter output = new();
        await new ImageEnricher(store, downloader, new FixedClock(Now), output, excluded).RunAsync(CancellationToken.None);
        return (store, downloader, output.ToString());
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeStore(string[] urls) : IImageStore
    {
        public List<string> Calls { get; } = [];

        public List<(string Url, bool Kept)> Saved { get; } = [];

        public DateTimeOffset KeptBefore { get; private set; }

        public (DateTimeOffset Refresh, DateTimeOffset Unreadable) Asked { get; private set; }

        public Task<IReadOnlyList<string>> GetImagesToFetchAsync(DateTimeOffset refreshBefore, DateTimeOffset unreadableBefore, CancellationToken cancellationToken)
        {
            Calls.Add("list");
            Asked = (refreshBefore, unreadableBefore);
            return Task.FromResult<IReadOnlyList<string>>(urls);
        }

        public Task SaveImageAsync(string url, StoredImage? image, DateTimeOffset fetchedAt, CancellationToken cancellationToken)
        {
            if (Calls[^1] != "save")
            {
                Calls.Add("save");
            }

            Saved.Add((url, image is not null));
            return Task.CompletedTask;
        }

        public Task<int> PurgeImagesAsync(DateTimeOffset keptBefore, CancellationToken cancellationToken)
        {
            Calls.Add("purge");
            KeptBefore = keptBefore;
            return Task.FromResult(3);
        }
    }

    private sealed class FakeDownloader(Dictionary<string, ImageDownload> downloads) : IImageDownloader
    {
        public List<string> Asked { get; } = [];

        public Task<ImageDownload> DownloadAsync(string url, CancellationToken cancellationToken)
        {
            Asked.Add(url);
            return Task.FromResult(downloads[url]);
        }
    }
}
