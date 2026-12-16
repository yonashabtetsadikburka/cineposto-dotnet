using System.Net;
using CinePosto.Connectors.Images;
using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Images;

namespace CinePosto.Connectors.Tests.Images;

/// <summary><c>Images/poster_20x30.jpg</c> is a plain coloured rectangle made with Pillow for these tests.</summary>
public class ImageSizeReaderTests
{
    private const string Url = "https://www.cinema.example.test/locandine/film.jpg";

    private static readonly byte[] Poster = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Images", "poster_20x30.jpg"));

    [Fact]
    public async Task ReadAsync_AsksForTheStartOfTheImage_AndReadsItsSize()
    {
        ImageHandler handler = new(HttpStatusCode.PartialContent, Poster);

        ImageSizeLookup lookup = await Reader(handler).ReadAsync(Url, CancellationToken.None);

        Assert.Equal(new ImageSizeLookup(ImageSizeLookupStatus.Found, new ImageSize(20, 30)), lookup);
        HttpRequestMessage request = Assert.Single(handler.Requests);
        Assert.Equal(Url, request.RequestUri!.AbsoluteUri);
        Assert.Equal("bytes=0-65535", request.Headers.Range!.ToString());
    }

    [Fact]
    public async Task ReadAsync_ASiteThatSendsTheWholeFile_IsReadNoFurtherThanTheStart()
    {
        byte[] large = [.. Poster, .. new byte[1_000_000]];
        ImageHandler handler = new(HttpStatusCode.OK, large);

        ImageSizeLookup lookup = await Reader(handler).ReadAsync(Url, CancellationToken.None);

        Assert.Equal(ImageSizeLookupStatus.Found, lookup.Status);
        Assert.InRange(handler.BytesRead, 0, ImageSize.HeaderLength);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, ImageSizeLookupStatus.Unreadable, null)]
    [InlineData(HttpStatusCode.Gone, ImageSizeLookupStatus.Unreadable, null)]
    [InlineData(HttpStatusCode.Forbidden, ImageSizeLookupStatus.Refused, "HTTP 403")]
    [InlineData(HttpStatusCode.Unauthorized, ImageSizeLookupStatus.Refused, "HTTP 401")]
    [InlineData(HttpStatusCode.TooManyRequests, ImageSizeLookupStatus.Refused, "HTTP 429")]
    [InlineData(HttpStatusCode.InternalServerError, ImageSizeLookupStatus.Failed, "HTTP 500")]
    public async Task ReadAsync_AnAnswerThatIsNotAnImage_IsReported(HttpStatusCode status, ImageSizeLookupStatus expected, string? failure)
    {
        ImageSizeLookup lookup = await Reader(new ImageHandler(status, Poster)).ReadAsync(Url, CancellationToken.None);

        Assert.Equal(new ImageSizeLookup(expected, FailureType: failure), lookup);
    }

    [Fact]
    public async Task ReadAsync_APageInsteadOfAnImage_IsUnreadable()
    {
        ImageHandler handler = new(HttpStatusCode.OK, "<!DOCTYPE html><html><body>Locandina</body></html>"u8.ToArray());

        Assert.Equal(new ImageSizeLookup(ImageSizeLookupStatus.Unreadable), await Reader(handler).ReadAsync(Url, CancellationToken.None));
    }

    [Fact]
    public async Task ReadAsync_AnEmptyAnswer_IsUnreadable()
    {
        Assert.Equal(new ImageSizeLookup(ImageSizeLookupStatus.Unreadable), await Reader(new ImageHandler(HttpStatusCode.OK, [])).ReadAsync(Url, CancellationToken.None));
    }

    [Fact]
    public async Task ReadAsync_ANetworkError_IsAFailure()
    {
        ImageHandler handler = new(HttpStatusCode.OK, Poster) { Fail = true };

        Assert.Equal(
            new ImageSizeLookup(ImageSizeLookupStatus.Failed, FailureType: nameof(HttpRequestException)),
            await Reader(handler).ReadAsync(Url, CancellationToken.None));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/locandine/film.jpg")]
    [InlineData("ftp://cinema.example.test/film.jpg")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:image/png;base64,iVBORw0KGgo=")]
    public async Task ReadAsync_AnAddressThatIsNotAWebAddress_IsNotAsked(string url)
    {
        ImageHandler handler = new(HttpStatusCode.OK, Poster);

        Assert.Equal(new ImageSizeLookup(ImageSizeLookupStatus.Unreadable), await Reader(handler).ReadAsync(url, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ReadAsync_Cancelled_Throws()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Reader(new ImageHandler(HttpStatusCode.OK, Poster)).ReadAsync(Url, cancelled.Token));
    }

    private static ImageSizeReader Reader(ImageHandler handler) => new(new HttpClient(handler), TimeSpan.Zero);

    private sealed class ImageHandler(HttpStatusCode status, byte[] body) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public bool Fail { get; init; }

        public long BytesRead { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(request);
            if (Fail)
            {
                throw new HttpRequestException("network");
            }

            return Task.FromResult(new HttpResponseMessage(status) { Content = new StreamContent(new CountingStream(body, this)) });
        }

        private sealed class CountingStream(byte[] buffer, ImageHandler owner) : MemoryStream(buffer)
        {
            public override int Read(byte[] buffer, int offset, int count) => Counted(base.Read(buffer, offset, count));

            // The asynchronous reads of a MemoryStream call these two.
            public override int Read(Span<byte> buffer) => Counted(base.Read(buffer));

            private int Counted(int read)
            {
                owner.BytesRead += read;
                return read;
            }
        }
    }
}
