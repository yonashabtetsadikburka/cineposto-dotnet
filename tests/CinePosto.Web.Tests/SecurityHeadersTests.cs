using System.Net;
using System.Text.RegularExpressions;

namespace CinePosto.Web.Tests;

/// <summary>
/// Every answer of the site carries the security headers, and nothing in the pages or scripts needs what the content
/// security policy forbids: a script or a style written in the page, or an event handler in an attribute.
/// </summary>
public sealed partial class SecurityHeadersTests(SiteFixture fixture) : IClassFixture<SiteFixture>
{
    private static readonly string[] Pages =
    [
        "/", "/film", "/film/" + TestSite.KnownFilm, "/cinema", "/cinema?vista=mappa", "/cinema/uci-perugia",
        "/cinema/umbria", "/cerca?q=nebbia", "/come-funziona", "/privacy-e-cookie", "/senza-rete",
    ];

    private TestSite Site => fixture.Site;

    [Theory]
    [InlineData("/")]
    [InlineData("/film/" + TestSite.KnownFilm)]
    [InlineData("/css/base.css")]
    [InlineData("/js/app.js")]
    [InlineData("/no-such-page")]
    [InlineData("/health")]
    public async Task EveryAnswer_CarriesTheSecurityHeaders(string path)
    {
        (_, _, HttpResponseMessage response) = await Site.GetAsync(path);

        Assert.Equal(SecurityHeaders.ContentSecurityPolicy(WebSettings.DefaultMapTileUrl), Header(response, "Content-Security-Policy"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
        Assert.Equal(SecurityHeaders.PermissionsPolicy, Header(response, "Permissions-Policy"));
        Assert.Equal("same-origin", Header(response, "Cross-Origin-Opener-Policy"));
        Assert.Equal("max-age=31536000", Header(response, "Strict-Transport-Security"));
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
    }

    [Fact]
    public void ThePolicy_AllowsOnlyWhatThePagesLoad()
    {
        string policy = SecurityHeaders.ContentSecurityPolicy(WebSettings.DefaultMapTileUrl);

        Assert.Contains("script-src 'self';", policy);
        Assert.Contains("style-src 'self';", policy);
        Assert.Contains("img-src 'self' data: https://tile.openstreetmap.org;", policy);
        Assert.Contains("frame-src https://www.youtube-nocookie.com;", policy);
        Assert.Contains("form-action 'self' https://calendar.google.com;", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.DoesNotContain("unsafe", policy);
    }

    [Fact]
    public void AnotherServerOfMapTiles_IsAllowedForTheImages()
    {
        Assert.Contains("img-src 'self' data: https://tiles.example.org:8443;", SecurityHeaders.ContentSecurityPolicy("https://tiles.example.org:8443/osm/{z}/{x}/{y}.png"));
    }

    [Fact]
    public void TheSourcesOfTheCode_AreThoseOfThePolicy()
    {
        // The player of the trailer and the address of Google Calendar are written in the code: if one changes, the
        // policy has to follow.
        string policy = SecurityHeaders.ContentSecurityPolicy(WebSettings.DefaultMapTileUrl);
        string film = File.ReadAllText(Path.Combine(TestSite.WebRoot(), "js", "film.js"));

        Assert.Contains("https://www.youtube-nocookie.com/embed/", film);
        Assert.StartsWith("https://calendar.google.com/", CinePosto.Web.Calendar.GoogleCalendar.Base);
        Assert.Contains("https://www.youtube-nocookie.com", policy);
    }

    [Fact]
    public async Task NoPage_HasAScriptAStyleOrAHandlerWrittenInIt()
    {
        foreach (string path in Pages)
        {
            (HttpStatusCode status, string body, _) = await Site.GetAsync(path);

            Assert.Equal(HttpStatusCode.OK, status);
            // The JSON-LD of the film and cinema pages is data, which browsers do not run.
            Assert.Empty(InlineScript().Matches(body));
            Assert.Empty(StyleElementOrAttribute().Matches(body));
            Assert.Empty(EventHandler().Matches(body));
        }
    }

    [Fact]
    public void NoScript_WritesAStyleOrAHandlerIntoThePage_OrRunsText()
    {
        foreach (string path in Directory.GetFiles(Path.Combine(TestSite.WebRoot(), "js"), "*.js"))
        {
            string code = File.ReadAllText(path);

            Assert.False(StyleElementOrAttribute().IsMatch(code), $"{Path.GetFileName(path)} writes a style into the page");
            Assert.False(EventHandler().IsMatch(code), $"{Path.GetFileName(path)} writes an event handler into the page");
            Assert.False(RunsText().IsMatch(code), $"{Path.GetFileName(path)} runs text as code");
        }
    }

    private static string Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out IEnumerable<string>? values) ? string.Join(", ", values) : string.Empty;

    [GeneratedRegex(@"<script(?![^>]*\bsrc=)(?![^>]*type=""application/ld\+json"")[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex InlineScript();

    [GeneratedRegex(@"<style[\s>]|\sstyle=[""']", RegexOptions.IgnoreCase)]
    private static partial Regex StyleElementOrAttribute();

    [GeneratedRegex(@"<[a-z][^>]*\son[a-z]+=[""']", RegexOptions.IgnoreCase)]
    private static partial Regex EventHandler();

    [GeneratedRegex(@"\beval\s*\(|new\s+Function\s*\(|setTimeout\s*\(\s*['""`]|setInterval\s*\(\s*['""`]")]
    private static partial Regex RunsText();
}
