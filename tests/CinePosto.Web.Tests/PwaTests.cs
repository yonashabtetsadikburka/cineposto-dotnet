using System.Buffers.Binary;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CinePosto.Web.Tests;

/// <summary>The parts of the site that make it an app: manifest, icons, service worker and the page without a connection.</summary>
public sealed partial class PwaTests : IAsyncLifetime
{
    private TestSite? _site;

    private TestSite Site => _site!;

    public async Task InitializeAsync() => _site = await TestSite.StartAsync();

    public async Task DisposeAsync() => await Site.DisposeAsync();

    [Theory]
    [InlineData(null, "it", "#0C0B0B", "Tutti i cinema d'Umbria in un posto: film e orari.")]
    [InlineData("cp_lang=en; cp_theme=light", "en", "#F6F3EE", null)]
    public async Task TheManifest_IsInTheLanguageAndThemeOfTheVisitor(string? cookie, string language, string color, string? description)
    {
        (HttpStatusCode status, string body, HttpResponseMessage response) = await Site.GetAsync("/manifest.webmanifest", cookie);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("application/manifest+json", response.Content.Headers.ContentType?.MediaType);
        JsonElement manifest = JsonDocument.Parse(body).RootElement;
        Assert.Equal("CinePosto", manifest.GetProperty("name").GetString());
        Assert.Equal("/", manifest.GetProperty("start_url").GetString());
        Assert.Equal("standalone", manifest.GetProperty("display").GetString());
        Assert.Equal(language, manifest.GetProperty("lang").GetString());
        Assert.Equal(color, manifest.GetProperty("theme_color").GetString());
        Assert.Equal(color, manifest.GetProperty("background_color").GetString());
        string text = manifest.GetProperty("description").GetString()!;
        Assert.NotEmpty(text);
        if (description is not null)
        {
            Assert.Equal(description, text);
        }
    }

    [Fact]
    public async Task TheIcons_AreServedInTheSizeTheManifestSays()
    {
        (_, string body, _) = await Site.GetAsync("/manifest.webmanifest");
        List<(string Path, string Size, string Purpose)> icons = [.. JsonDocument.Parse(body).RootElement.GetProperty("icons").EnumerateArray()
            .Select(i => (i.GetProperty("src").GetString()!, i.GetProperty("sizes").GetString()!, i.GetProperty("purpose").GetString()!))];

        Assert.Contains(icons, i => i is { Size: "192x192", Purpose: "any" });
        Assert.Contains(icons, i => i is { Size: "512x512", Purpose: "any" });
        Assert.Contains(icons, i => i is { Size: "512x512", Purpose: "maskable" });
        foreach ((string path, string size, _) in icons.Append(("/assets/icons/apple-touch-icon.png", "180x180", "any")))
        {
            byte[] bytes = await Site.Client.GetByteArrayAsync(path);
            Assert.Equal([0x89, 0x50, 0x4E, 0x47], bytes[..4]);
            Assert.Equal(size, $"{BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16))}x{BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20))}");
        }
    }

    [Fact]
    public void TheColorsOutsideTheStyles_AreTheOnesOfTheStyles()
    {
        string css = File.ReadAllText(Path.Combine(TestSite.WebRoot(), "css", "variables.css"));

        // The light colors are written twice: for the light theme, and for the theme of the device.
        Assert.Equal([SiteManifest.PageColor("dark"), SiteManifest.PageColor("light"), SiteManifest.PageColor("light")], PageColors().Matches(css).Select(m => m.Groups[1].Value));
    }

    [Fact]
    public async Task EveryPage_LinksTheManifest_AndHasTheNoticeHidden_WithTheTimeItWasDrawn()
    {
        (_, string body, _) = await Site.GetAsync("/film");

        Assert.Contains("<link rel=\"manifest\" href=\"/manifest.webmanifest\" crossorigin=\"use-credentials\" />", body, StringComparison.Ordinal);
        Assert.Contains("<link rel=\"apple-touch-icon\" href=\"/assets/icons/apple-touch-icon.png\" />", body, StringComparison.Ordinal);
        Assert.Contains("id=\"offlineNotice\" hidden>", body, StringComparison.Ordinal);
        Assert.Contains("salvata oggi alle 14:37", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePageWithoutAConnection_OffersToTryAgain_AndSaysNothingThatGetsOld()
    {
        (HttpStatusCode status, string body, _) = await Site.GetAsync("/senza-rete");
        (_, string english, _) = await Site.GetAsync("/senza-rete", "cp_lang=en");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("<h1 class=\"state-title\">Sei senza connessione</h1>", body, StringComparison.Ordinal);
        Assert.Contains("<a class=\"btn primary\" href=\"\">Riprova</a>", body, StringComparison.Ordinal);
        Assert.Contains("<meta name=\"robots\" content=\"noindex\" />", body, StringComparison.Ordinal);
        Assert.DoesNotContain("footer-updated", body, StringComparison.Ordinal);
        Assert.Contains("You are offline</h1>", english, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheServiceWorker_IsServedFromTheRoot_AndEveryFileItSavesExists()
    {
        (HttpStatusCode status, string body, HttpResponseMessage response) = await Site.GetAsync("/sw.js");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        // Always checked again, so a new version is found at the next visit.
        Assert.True(response.Headers.CacheControl?.NoCache);
        // One missing file would stop the whole installation.
        List<string> paths = [.. Paths().Matches(Precache().Match(body).Groups[1].Value).Select(m => m.Groups[1].Value)];
        Assert.True(paths.Count > 20);
        foreach (string path in paths)
        {
            (HttpStatusCode found, _, _) = await Site.GetAsync(path);
            Assert.True(found == HttpStatusCode.OK, $"{path} answered {found}");
        }
    }

    [GeneratedRegex(@"--bg:\s*(#[0-9A-Fa-f]{6});")]
    private static partial Regex PageColors();

    [GeneratedRegex(@"const PRECACHE = \[([\s\S]*?)\];")]
    private static partial Regex Precache();

    [GeneratedRegex("'([^']+)'")]
    private static partial Regex Paths();
}
