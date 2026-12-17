using System.Net;
using System.Text.RegularExpressions;
using CinePosto.Web.Catalog;

namespace CinePosto.Web.Tests;

/// <summary>
/// The images of the films come from the site (<c>/immagini/{key}</c>), never from another one. The fake Api of
/// <see cref="TestSite"/> keeps the poster of "Nebbia sul Lago" (<see cref="TestSite.KnownImage"/>).
/// </summary>
public sealed partial class FilmImagesTests(SiteFixture fixture) : IClassFixture<SiteFixture>
{
    private const string KnownPath = FilmImages.PathPrefix + TestSite.KnownImage;

    private TestSite Site => fixture.Site;

    [Fact]
    public async Task ThePoster_IsShownFromTheSite()
    {
        (_, string body, _) = await Site.GetAsync("/film/" + TestSite.KnownFilm);

        Assert.Contains($"<img class=\"poster-art\" data-poster src=\"{KnownPath}\"", body);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/film")]
    [InlineData("/film/" + TestSite.KnownFilm)]
    [InlineData("/cinema")]
    [InlineData("/cinema/uci-perugia")]
    [InlineData("/cerca?q=nebbia")]
    public async Task NoPage_LoadsAnImageFromAnotherSite(string path)
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Empty(ExternalImages().Matches(body));
    }

    [Fact]
    public async Task AKeptImage_IsServed_AndMayBeKeptByTheBrowser()
    {
        (HttpStatusCode status, _, HttpResponseMessage response) = await Site.GetAsync(KnownPath);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(TestSite.KnownImageBytes, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(FilmImages.CacheControl, response.Headers.CacheControl?.ToString());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").First());
    }

    [Theory]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("not-a-key")]
    [InlineData("4F2A0C1E9B7D3A5F6E8C0B2D4A6F8E0C1B3D5F7A9C2E4B6D8F0A1C3E5B7D9F1A")]
    public async Task AnyOtherImage_IsAnEmptyNotFound(string key)
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync(FilmImages.PathPrefix + key);

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Empty(body);
    }

    [Fact]
    public async Task TheStructuredData_GivesTheFullAddressOfThePoster()
    {
        await using TestSite site = await TestSite.StartAsync(settings: new Dictionary<string, string?>
        {
            ["CINEPOSTO_PUBLIC_BASE_URL"] = "https://cineposto.example",
        });

        (_, string body, _) = await site.GetAsync("/film/" + TestSite.KnownFilm);

        Assert.Contains($"\"image\":\"https://cineposto.example{KnownPath}\"", body);
    }

    [Theory]
    [InlineData(TestSite.KnownImage, KnownPath)]
    [InlineData("https://image.tmdb.org/t/p/w500/x.jpg", null)]
    [InlineData("../secret", null)]
    [InlineData(null, null)]
    public void OnlyAKey_BecomesAnAddressOnTheSite(string? key, string? path)
    {
        Assert.Equal(path, FilmImages.PathOf(key));
    }

    [GeneratedRegex("<(?:img|source)\\b[^>]*\\b(?:src|srcset)=\"(?:https?:)?//", RegexOptions.IgnoreCase)]
    private static partial Regex ExternalImages();
}
