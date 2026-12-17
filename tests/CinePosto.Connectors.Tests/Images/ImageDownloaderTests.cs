using System.Net;
using CinePosto.Connectors.Images;
using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Images;

namespace CinePosto.Connectors.Tests.Images;

/// <summary><c>Images/poster_20x30.jpg</c> is a plain coloured rectangle made with Pillow for these tests.</summary>
public class ImageDownloaderTests
{
    private const string Url = "https://www.cinema.example.test/locandine/film.jpg";

    private static readonly byte[] Poster = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Images", "poster_20x30.jpg"));

    [Fact]
    public async Task DownloadAsync_KeepsTheWholeImage_AsItIs()
    {
        ImageHandler handler = new(HttpStatusCode.OK, Poster);

        ImageDownload download = await Downloader(handler).DownloadAsync(Url, CancellationToken.None);

        Assert.Equal(ImageDownloadStatus.Found, download.Status);
        Assert.Equal(Poster, download.Image!.Bytes);
        Assert.Equal("image/jpeg", download.Image.ContentType);
        Assert.Equal(ImageFile.KeyOf(Poster), download.Image.Key);
        HttpRequestMessage request = Assert.Single(handler.Requests);
        Assert.Equal(Url, request.RequestUri!.AbsoluteUri);
        Assert.Null(request.Headers.Range);
    }

    [Fact]
    public async Task DownloadAsync_ATypeThatTheSiteGetsWrong_IsReadFromTheBytes()
    {
        ImageHandler handler = new(HttpStatusCode.OK, Poster) { ContentType = "text/html" };

        ImageDownload download = await Downloader(handler).DownloadAsync(Url, CancellationToken.None);

        Assert.Equal("image/jpeg", download.Image?.ContentType);
    }

    [Fact]
    public async Task DownloadAsync_AFileTooLarge_IsUnreadable_AndReadNoFurtherThanTheLimit()
    {
        byte[] large = [.. Poster, .. new byte[ImageFile.MaxBytes]];
        ImageHandler handler = new(HttpStatusCode.OK, large) { HideLength = true };

        ImageDownload download = await Downloader(handler).DownloadAsync(Url, CancellationToken.None);

        Assert.Equal(new ImageDownload(ImageDownloadStatus.Unreadable), download);
        Assert.InRange(handler.BytesRead, 0, ImageFile.MaxBytes + 1);
    }

    [Fact]
    public async Task DownloadAsync_AFileSaidToBeTooLarge_IsNotRead()
    {
        ImageHandler handler = new(HttpStatusCode.OK, [.. Poster, .. new byte[ImageFile.MaxBytes]]);

        Assert.Equal(new ImageDownload(ImageDownloadStatus.Unreadable), await Downloader(handler).DownloadAsync(Url, CancellationToken.None));
        Assert.Equal(0, handler.BytesRead);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, ImageDownloadStatus.Unreadable, null)]
    [InlineData(HttpStatusCode.Gone, ImageDownloadStatus.Unreadable, null)]
    [InlineData(HttpStatusCode.Forbidden, ImageDownloadStatus.Refused, "HTTP 403")]
    [InlineData(HttpStatusCode.Unauthorized, ImageDownloadStatus.Refused, "HTTP 401")]
    [InlineData(HttpStatusCode.TooManyRequests, ImageDownloadStatus.Refused, "HTTP 429")]
    [InlineData(HttpStatusCode.InternalServerError, ImageDownloadStatus.Failed, "HTTP 500")]
    public async Task DownloadAsync_AnAnswerThatIsNotAnImage_IsReported(HttpStatusCode status, ImageDownloadStatus expected, string? failure)
    {
        ImageDownload download = await Downloader(new ImageHandler(status, Poster)).DownloadAsync(Url, CancellationToken.None);

        Assert.Equal(new ImageDownload(expected, FailureType: failure), download);
    }

    [Fact]
    public async Task DownloadAsync_APageInsteadOfAnImage_OrNothing_IsUnreadable()
    {
        ImageHandler page = new(HttpStatusCode.OK, "<!DOCTYPE html><html><body>Locandina</body></html>"u8.ToArray());

        Assert.Equal(new ImageDownload(ImageDownloadStatus.Unreadable), await Downloader(page).DownloadAsync(Url, CancellationToken.None));
        Assert.Equal(new ImageDownload(ImageDownloadStatus.Unreadable), await Downloader(new ImageHandler(HttpStatusCode.OK, [])).DownloadAsync(Url, CancellationToken.None));
    }

    [Fact]
    public async Task DownloadAsync_ANetworkError_IsAFailure()
    {
        ImageHandler handler = new(HttpStatusCode.OK, Poster) { Fail = true };

        Assert.Equal(
            new ImageDownload(ImageDownloadStatus.Failed, FailureType: nameof(HttpRequestException)),
            await Downloader(handler).DownloadAsync(Url, CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/locandine/film.jpg")]
    [InlineData("ftp://cinema.example.test/film.jpg")]
    [InlineData("file:///etc/passwd")]
    [InlineData("data:image/png;base64,iVBORw0KGgo=")]
    public async Task DownloadAsync_AnAddressThatIsNotAWebAddress_IsNotAsked(string url)
    {
        ImageHandler handler = new(HttpStatusCode.OK, Poster);

        Assert.Equal(new ImageDownload(ImageDownloadStatus.Unreadable), await Downloader(handler).DownloadAsync(url, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task DownloadAsync_Cancelled_Throws()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Downloader(new ImageHandler(HttpStatusCode.OK, Poster)).DownloadAsync(Url, cancelled.Token));
    }

    private static ImageDownloader Downloader(ImageHandler handler) => new(new HttpClient(handler), TimeSpan.Zero);

    private sealed class ImageHandler(HttpStatusCode status, byte[] body) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public bool Fail { get; init; }

        public bool HideLength { get; init; }

        public string ContentType { get; init; } = "image/jpeg";

        public long BytesRead { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(request);
            if (Fail)
            {
                throw new HttpRequestException("network");
            }

            StreamContent content = new(new CountingStream(body, this, HideLength));
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(ContentType);
            if (!HideLength)
            {
                content.Headers.ContentLength = body.Length;
            }

            return Task.FromResult(new HttpResponseMessage(status) { Content = content });
        }

        // Without a length the stream cannot be measured, as a chunked answer.
        private sealed class CountingStream(byte[] buffer, ImageHandler owner, bool hideLength) : MemoryStream(buffer)
        {
            public override bool CanSeek => !hideLength && base.CanSeek;

            public override int Read(byte[] buffer, int offset, int count) => Counted(base.Read(buffer, offset, count));

            public override int Read(Span<byte> buffer) => Counted(base.Read(buffer));

            private int Counted(int read)
            {
                owner.BytesRead += read;
                return read;
            }
        }
    }
}
