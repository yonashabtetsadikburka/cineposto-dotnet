using System.Net;
using Microsoft.Extensions.Configuration;

namespace CinePosto.Web.Tests;

/// <summary>
/// The site behind a proxy (<see cref="WebSettings.TrustedProxiesKey"/>): the address and the scheme of the visitor come
/// from a trusted proxy only, and nothing the visitor writes in a header ends up in what the site gives back.
/// </summary>
public sealed class ProxyTests
{
    private const string Reminder = "/promemoria/ics?film=nebbia-sul-lago&spettacolo=uci-perugia/2026-09-22/21:00&avviso=60";

    private static Task<TestSite> StartAsync(string? proxies, string? publicUrl = null, string? cdn = null) =>
        TestSite.StartAsync(settings: new Dictionary<string, string?>
        {
            [WebSettings.PageRequestsPerMinuteKey] = "10",
            [WebSettings.TrustedProxiesKey] = proxies,
            [WebSettings.PublicBaseUrlKey] = publicUrl,
            [WebSettings.CdnNetworksKey] = cdn,
        });

    // The nodes of the content delivery network in these tests: a documentation range.
    private const string Cdn = "203.0.113.0/24, 2001:db8:cd::/48";

    [Theory]
    [InlineData(null, false, 0)]
    [InlineData("", false, 0)]
    [InlineData("any", true, 0)]
    [InlineData(" ANY ", true, 0)]
    [InlineData("10.0.0.4", false, 1)]
    [InlineData("10.0.0.0/16, fd00::/8,127.0.0.1", false, 3)]
    public void TheProxies_AreAnyOrAddressesAndNetworks(string? value, bool any, int networks)
    {
        WebSettings? settings = WebSettings.Read(Configuration(value), out string? error);

        Assert.Null(error);
        Assert.Equal(any, settings!.TrustAnyProxy);
        Assert.Equal(networks, settings.TrustedProxies?.Count ?? 0);
    }

    [Theory]
    [InlineData("everyone")]
    [InlineData("10.0.0.0/33")]
    [InlineData("10.0.0.4, proxy.local")]
    [InlineData(",")]
    public void AnythingElse_StopsTheSite(string value)
    {
        Assert.Null(WebSettings.Read(Configuration(value), out string? error));
        Assert.Contains(WebSettings.TrustedProxiesKey, error);
    }

    [Fact]
    public async Task BehindATrustedProxy_EachVisitorHasItsOwnLimit_TakenFromTheAddressTheProxyAdded()
    {
        await using TestSite site = await StartAsync("127.0.0.1");

        for (int i = 0; i < 10; i++)
        {
            // The first address is written by the visitor: only the last one, added by the proxy, counts.
            Assert.Equal(HttpStatusCode.OK, await GetAsync(site, "/privacy-e-cookie", $"198.51.100.{i}, 203.0.113.1"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await GetAsync(site, "/privacy-e-cookie", "203.0.113.1"));
        Assert.Equal(HttpStatusCode.OK, await GetAsync(site, "/privacy-e-cookie", "203.0.113.2"));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("203.0.113.0/24", 1)]
    [InlineData("203.0.113.0/24, 2001:db8:cd::/48 ,198.51.100.9", 3)]
    public void TheNetworksOfACdn_AreOptional(string? value, int networks)
    {
        WebSettings? settings = WebSettings.Read(Configuration("any", value), out string? error);

        Assert.Null(error);
        Assert.Equal(networks, settings!.CdnNetworks?.Count ?? 0);
    }

    [Theory]
    [InlineData("any", "cloudflare")]
    [InlineData("any", ",")]
    [InlineData("any", "203.0.113.0/40")]
    [InlineData(null, "203.0.113.0/24")]
    public void TheNetworksOfACdn_MustBeNetworks_AndNeedATrustedProxy(string? proxies, string value)
    {
        Assert.Null(WebSettings.Read(Configuration(proxies, value), out string? error));
        Assert.Contains(WebSettings.CdnNetworksKey, error);
    }

    [Fact]
    public async Task BehindACdn_EachVisitorHasItsOwnLimit_WhicheverNodeTheyCameThrough()
    {
        await using TestSite site = await StartAsync("127.0.0.1", cdn: Cdn);

        for (int i = 0; i < 10; i++)
        {
            // What the visitor wrote, then the visitor as the network saw them, then the node as the proxy saw it.
            Assert.Equal(HttpStatusCode.OK, await GetAsync(site, "/privacy-e-cookie", $"10.9.9.9, 198.51.100.7, 203.0.113.{i}"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await GetAsync(site, "/privacy-e-cookie", "198.51.100.7, 203.0.113.200"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await GetAsync(site, "/privacy-e-cookie", "198.51.100.7, 2001:db8:cd::1"));
        Assert.Equal(HttpStatusCode.OK, await GetAsync(site, "/privacy-e-cookie", "198.51.100.8, 203.0.113.1"));
    }

    [Fact]
    public async Task WithoutTheCdn_TheAddressWrittenByTheVisitorIsIgnored()
    {
        await using TestSite site = await StartAsync("127.0.0.1", cdn: Cdn);

        for (int i = 0; i < 10; i++)
        {
            // Not a node of the network: the address before it is the visitor's own writing.
            Assert.Equal(HttpStatusCode.OK, await GetAsync(site, "/privacy-e-cookie", $"198.51.100.{i}, 192.0.2.50"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await GetAsync(site, "/privacy-e-cookie", "198.51.100.99, 192.0.2.50"));
    }

    [Theory]
    [InlineData("203.0.113.5")]
    [InlineData("not-an-address, 203.0.113.5")]
    public async Task ANodeOfTheCdn_WithoutAVisitorBeforeIt_CountsAsItself(string forwardedFor)
    {
        await using TestSite site = await StartAsync("127.0.0.1", cdn: Cdn);

        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await GetAsync(site, "/privacy-e-cookie", forwardedFor));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await GetAsync(site, "/privacy-e-cookie", "203.0.113.5"));
    }

    [Fact]
    public async Task WithoutATrustedProxy_TheForwardedAddressIsIgnored()
    {
        await using TestSite site = await StartAsync(null);

        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await GetAsync(site, "/privacy-e-cookie", $"203.0.113.{i}"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await GetAsync(site, "/privacy-e-cookie", "203.0.113.99"));
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("any", true)]
    [InlineData("10.0.0.0/8", false)]
    [InlineData(null, false)]
    public async Task TheCookies_AreSecure_WhenATrustedProxySaysTheVisitorUsesHttps(string? proxies, bool secure)
    {
        await using TestSite site = await StartAsync(proxies);
        using HttpRequestMessage request = new(HttpMethod.Post, "/preferenze") { Content = new FormUrlEncodedContent([new("tema", "light")]) };
        request.Headers.Add("X-Forwarded-Proto", "https");
        request.Headers.Add("X-Forwarded-For", "203.0.113.1");

        HttpResponseMessage response = await site.Client.SendAsync(request);
        string cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));

        Assert.StartsWith("cp_theme=light;", cookie, StringComparison.Ordinal);
        Assert.Equal(secure, cookie.Contains("; secure", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task TheReminder_NeverWritesTheHostOfTheRequest()
    {
        await using TestSite site = await StartAsync(null);

        string file = await ReminderAsync(site);

        Assert.DoesNotContain("evil.example", file, StringComparison.Ordinal);
        Assert.DoesNotContain("\nURL", file, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheReminder_LinksThePageOfTheFilm_AtThePublicAddress()
    {
        await using TestSite site = await StartAsync(null, "https://cineposto.example");

        string file = (await ReminderAsync(site)).Replace("\r\n ", string.Empty, StringComparison.Ordinal);

        Assert.Contains("\r\nURL:https://cineposto.example/film/nebbia-sul-lago\r\n", file, StringComparison.Ordinal);
        Assert.DoesNotContain("evil.example", file, StringComparison.Ordinal);
    }

    private static async Task<string> ReminderAsync(TestSite site)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, Reminder);
        request.Headers.Host = "evil.example";
        HttpResponseMessage response = await site.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<HttpStatusCode> GetAsync(TestSite site, string path, string forwardedFor)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return (await site.Client.SendAsync(request)).StatusCode;
    }

    private static IConfiguration Configuration(string? proxies, string? cdn = null) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        [WebSettings.ApiBaseUrlKey] = "http://api:8080",
        [WebSettings.TrustedProxiesKey] = proxies,
        [WebSettings.CdnNetworksKey] = cdn,
    }).Build();
}
