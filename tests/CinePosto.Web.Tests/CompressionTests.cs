using System.IO.Compression;
using System.Net;

namespace CinePosto.Web.Tests;

/// <summary>The answers of the site are compressed when the browser accepts it, except what is compressed already.</summary>
public sealed class CompressionTests(SiteFixture fixture) : IClassFixture<SiteFixture>
{
    private TestSite Site => fixture.Site;

    [Theory]
    [InlineData("/", "br")]
    [InlineData("/", "gzip")]
    [InlineData("/css/base.css", "br")]
    [InlineData("/js/app.js", "gzip")]
    [InlineData("/i18n/it.json", "br")]
    [InlineData("/api/v1/films", "br")]
    [InlineData("/assets/logo_header_dark.svg", "gzip")]
    public async Task TextAnswers_AreCompressed_AndGiveTheSameContent(string path, string encoding)
    {
        byte[] plain = await (await SendAsync(path, null)).Content.ReadAsByteArrayAsync();
        HttpResponseMessage compressed = await SendAsync(path, encoding);
        byte[] packed = await compressed.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, compressed.StatusCode);
        Assert.Equal([encoding], compressed.Content.Headers.ContentEncoding);
        Assert.Contains("Accept-Encoding", compressed.Headers.Vary);
        Assert.True(packed.Length < plain.Length, $"{packed.Length} bytes compressed, {plain.Length} plain");
        Assert.Equal(plain, Unpack(packed, encoding));
    }

    [Fact]
    public async Task APage_StillVariesWithTheLanguageAndTheCookies()
    {
        HttpResponseMessage page = await SendAsync("/", "br");

        Assert.Contains("Accept-Language", page.Headers.Vary);
        Assert.Contains("Cookie", page.Headers.Vary);
    }

    [Theory]
    [InlineData("/", null)]
    [InlineData("/favicon.ico", "br, gzip")]
    [InlineData("/immagini/" + TestSite.KnownImage, "br, gzip")]
    public async Task WithoutAcceptEncoding_OrForAnImage_NothingIsCompressed(string path, string? encoding)
    {
        HttpResponseMessage response = await SendAsync(path, encoding);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(response.Content.Headers.ContentEncoding);
    }

    private async Task<HttpResponseMessage> SendAsync(string path, string? encoding)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        if (encoding is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Encoding", encoding);
        }

        HttpResponseMessage response = await Site.Client.SendAsync(request);
        await response.Content.LoadIntoBufferAsync();
        return response;
    }

    private static byte[] Unpack(byte[] packed, string encoding)
    {
        using MemoryStream input = new(packed);
        using Stream unpacking = encoding == "br" ? new BrotliStream(input, CompressionMode.Decompress) : new GZipStream(input, CompressionMode.Decompress);
        using MemoryStream output = new();
        unpacking.CopyTo(output);
        return output.ToArray();
    }
}
