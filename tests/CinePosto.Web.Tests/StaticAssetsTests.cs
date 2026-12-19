using System.Net;
using System.Text.RegularExpressions;

namespace CinePosto.Web.Tests;

/// <summary>
/// The files of the site under <c>/v/{version}/</c> (<see cref="StaticAssets"/>): kept for a year in the current version,
/// checked on every load otherwise.
/// </summary>
public sealed partial class StaticAssetsTests(SiteFixture fixture) : IClassFixture<SiteFixture>
{
    private TestSite Site => fixture.Site;

    [Fact]
    public async Task ThePages_AskForTheFilesOfTheirVersion()
    {
        string prefix = await PrefixAsync();
        (_, string home, _) = await Site.GetAsync("/");
        (_, string map, _) = await Site.GetAsync("/cinema?vista=mappa");

        Assert.Matches("^/v/[0-9a-f]{12}$", prefix);
        foreach (string file in new[] { "/css/base.css", "/css/responsive.css", "/js/app.js", "/assets/logo_header_dark.svg", "/assets/tmdb.svg" })
        {
            Assert.Contains($"\"{prefix}{file}\"", home, StringComparison.Ordinal);
        }

        Assert.Contains($"\"{prefix}/vendor/leaflet/leaflet.js\"", map, StringComparison.Ordinal);
        Assert.Contains($"src=\"{prefix}/assets/", map, StringComparison.Ordinal);
        Assert.DoesNotMatch("(href|src)=\"/(css|js|vendor)/", home + map);
    }

    [Theory]
    [InlineData("/css/base.css")]
    [InlineData("/js/home.js")]
    [InlineData("/assets/fonts/dela-gothic-one-latin-400-normal.woff2")]
    [InlineData("/vendor/leaflet/leaflet.css")]
    public async Task AFileOfTheCurrentVersion_IsKeptForAYear_AndIsTheSameFile(string file)
    {
        string prefix = await PrefixAsync();
        (HttpStatusCode plainStatus, _, HttpResponseMessage plain) = await Site.GetAsync(file);
        (HttpStatusCode status, _, HttpResponseMessage versioned) = await Site.GetAsync(prefix + file);

        Assert.Equal(HttpStatusCode.OK, plainStatus);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("no-cache", plain.Headers.CacheControl?.ToString());
        Assert.Equal(StaticAssets.ImmutableCacheControl, versioned.Headers.CacheControl?.ToString());
        Assert.True(versioned.Headers.Contains("Content-Security-Policy"));
        Assert.Equal(await plain.Content.ReadAsByteArrayAsync(), await versioned.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task ThePreloadedFonts_AreTheFilesTheStylesheetAsksFor()
    {
        string prefix = await PrefixAsync();
        (_, string home, _) = await Site.GetAsync("/");
        (_, string fonts, _) = await Site.GetAsync(prefix + "/css/fonts.css");

        string[] preloaded = [.. PreloadedFont().Matches(home).Select(m => m.Groups[1].Value)];

        Assert.Equal(2, preloaded.Length);
        foreach (string url in preloaded)
        {
            // fonts.css sits in {prefix}/css/ and names the fonts as ../assets/fonts/…: the same address, so one download.
            Assert.StartsWith(prefix + "/assets/fonts/", url, StringComparison.Ordinal);
            Assert.Contains($"url('../assets/fonts/{Path.GetFileName(url)}')", fonts, StringComparison.Ordinal);
            (HttpStatusCode status, _, _) = await Site.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, status);
        }
    }

    [Fact]
    public async Task AFileOfAnotherVersion_IsTheCurrentFile_ButNotKept()
    {
        (HttpStatusCode status, string body, HttpResponseMessage response) = await Site.GetAsync("/v/000000000000/css/base.css");
        (_, string current, _) = await Site.GetAsync("/css/base.css");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(current, body);
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/film")]
    [InlineData("/css/missing.css")]
    [InlineData("/tests/sw.test.mjs")]
    [InlineData("/")]
    public async Task UnderAVersion_OnlyFilesAreServed(string path)
    {
        string prefix = await PrefixAsync();

        (HttpStatusCode status, _, HttpResponseMessage response) = await Site.GetAsync(prefix + path);

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.NotEqual(StaticAssets.ImmutableCacheControl, response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public void TheVersion_FollowsTheFiles_ButNotTheirTests()
    {
        string root = Path.Combine(Path.GetTempPath(), "cineposto-tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "css"));
            Directory.CreateDirectory(Path.Combine(root, "tests"));
            File.WriteAllText(Path.Combine(root, "css", "base.css"), "body { color: red; }");
            File.WriteAllText(Path.Combine(root, "tests", "a.test.mjs"), "one");
            string first = StaticAssets.FromFolder(root).Version;

            File.WriteAllText(Path.Combine(root, "tests", "a.test.mjs"), "two");
            string afterTest = StaticAssets.FromFolder(root).Version;
            File.WriteAllText(Path.Combine(root, "css", "base.css"), "body { color: blue; }");
            string afterStyle = StaticAssets.FromFolder(root).Version;

            Assert.Equal(first, afterTest);
            Assert.NotEqual(first, afterStyle);
            Assert.Equal("/v/abc/css/base.css", new StaticAssets("abc").Url("/css/base.css"));
            Assert.Throws<ArgumentException>(() => new StaticAssets("abc").Url("css/base.css"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private async Task<string> PrefixAsync()
    {
        (_, string home, _) = await Site.GetAsync("/");
        return Prefix().Match(home).Groups[1].Value;
    }

    [GeneratedRegex("href=\"(/v/[0-9a-f]+)/css/base\\.css\"")]
    private static partial Regex Prefix();

    [GeneratedRegex("<link rel=\"preload\" href=\"([^\"]+)\" as=\"font\" type=\"font/woff2\" crossorigin")]
    private static partial Regex PreloadedFont();
}
