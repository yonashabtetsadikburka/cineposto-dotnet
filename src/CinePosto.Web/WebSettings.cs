using System.Net;
using Microsoft.Extensions.Configuration;

namespace CinePosto.Web;

/// <summary>Settings of the web app, read from environment variables. Nothing here is secret.</summary>
public sealed record WebSettings(
    Uri ApiBaseUrl,
    Uri? PublicBaseUrl,
    bool AllowIndexing,
    string MapTileUrl,
    int PageRequestsPerMinute = WebSettings.DefaultPageRequestsPerMinute,
    IReadOnlyList<IPNetwork>? TrustedProxies = null,
    bool TrustAnyProxy = false,
    IReadOnlyList<IPNetwork>? CdnNetworks = null)
{
    /// <summary>Address of the Api, such as <c>http://api:8080</c>. Required.</summary>
    public const string ApiBaseUrlKey = "CINEPOSTO_API_BASE_URL";

    /// <summary>Public address of the site, used for canonical links. Optional: without it no canonical link is written.</summary>
    public const string PublicBaseUrlKey = "CINEPOSTO_PUBLIC_BASE_URL";

    /// <summary>
    /// <c>true</c> lets search engines index the pages. Off by default: The Space and UCI do not allow republishing
    /// their data (requirements, section 9), so the site is for personal use until that changes.
    /// </summary>
    public const string AllowIndexingKey = "CINEPOSTO_ALLOW_INDEXING";

    /// <summary>
    /// Where the images of the map come from, with <c>{z}</c>, <c>{x}</c> and <c>{y}</c>. Optional: the public server of
    /// OpenStreetMap (https://operations.osmfoundation.org/policies/tiles/). Another server must draw OpenStreetMap
    /// data too, because the map credits its contributors.
    /// </summary>
    public const string MapTileUrlKey = "CINEPOSTO_MAP_TILE_URL";

    /// <summary>The value of <see cref="MapTileUrlKey"/> when it is not set.</summary>
    public const string DefaultMapTileUrl = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";

    /// <summary>
    /// How many pages one address may ask in a minute (<see cref="RequestLimits"/>): as many at once, then one every
    /// 60/N seconds. The other limits follow from it. Optional.
    /// </summary>
    public const string PageRequestsPerMinuteKey = "CINEPOSTO_PAGE_REQUESTS_PER_MINUTE";

    /// <summary>The value of <see cref="PageRequestsPerMinuteKey"/> when it is not set.</summary>
    public const int DefaultPageRequestsPerMinute = 60;

    /// <summary>
    /// The proxies in front of the site, whose <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c> are believed:
    /// addresses or networks (<c>10.0.0.0/16</c>) separated by commas, or <c>any</c> when the site can be reached only
    /// through its proxy (Azure Container Apps). Optional: without it those headers are ignored, so a visitor cannot
    /// pass for another address.
    /// </summary>
    public const string TrustedProxiesKey = "CINEPOSTO_TRUSTED_PROXIES";

    /// <summary>
    /// The networks of a content delivery network in front of the proxies (Cloudflare), separated by commas. When the
    /// address a trusted proxy gives is in them, the address of the visitor is the one before it in
    /// <c>X-Forwarded-For</c>, which the network added. Optional, and only with <see cref="TrustedProxiesKey"/>.
    /// </summary>
    public const string CdnNetworksKey = "CINEPOSTO_CDN_NETWORKS";

    /// <summary>Reads the settings. Returns <see langword="null"/> and an error message when one is missing or wrong.</summary>
    public static WebSettings? Read(IConfiguration configuration, out string? error)
    {
        error = null;
        if (!TryReadBaseUrl(configuration[ApiBaseUrlKey], out Uri? api) || api is null)
        {
            error = $"{ApiBaseUrlKey} is missing or is not an http(s) address. Refusing to start.";
            return null;
        }

        string? publicText = configuration[PublicBaseUrlKey];
        if (!TryReadBaseUrl(publicText, out Uri? publicBase))
        {
            error = $"{PublicBaseUrlKey} is not an http(s) address.";
            return null;
        }

        string? indexingText = configuration[AllowIndexingKey];
        bool allowIndexing = false;
        if (!string.IsNullOrWhiteSpace(indexingText) && !bool.TryParse(indexingText, out allowIndexing))
        {
            error = $"{AllowIndexingKey} must be true or false.";
            return null;
        }

        string? tilesText = configuration[MapTileUrlKey];
        string tiles = string.IsNullOrWhiteSpace(tilesText) ? DefaultMapTileUrl : tilesText.Trim();
        if (!IsTileUrl(tiles))
        {
            error = $"{MapTileUrlKey} must be an http(s) address with {{z}}, {{x}} and {{y}}.";
            return null;
        }

        string? pagesText = configuration[PageRequestsPerMinuteKey];
        int pagesPerMinute = DefaultPageRequestsPerMinute;
        if (!string.IsNullOrWhiteSpace(pagesText)
            && (!int.TryParse(pagesText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out pagesPerMinute)
                || pagesPerMinute is < 10 or > 1_000_000))
        {
            error = $"{PageRequestsPerMinuteKey} must be a whole number from 10 to 1000000.";
            return null;
        }

        if (!TryReadProxies(configuration[TrustedProxiesKey], out List<IPNetwork> proxies, out bool anyProxy))
        {
            error = $"{TrustedProxiesKey} must be any, or addresses and networks (such as 10.0.0.0/16) separated by commas.";
            return null;
        }

        string? cdnText = configuration[CdnNetworksKey];
        List<IPNetwork> cdn = [];
        if (!string.IsNullOrWhiteSpace(cdnText) && (!TryReadNetworks(cdnText, cdn) || cdn.Count == 0))
        {
            error = $"{CdnNetworksKey} must be addresses and networks (such as 173.245.48.0/20) separated by commas.";
            return null;
        }

        if (cdn.Count > 0 && !anyProxy && proxies.Count == 0)
        {
            error = $"{CdnNetworksKey} needs {TrustedProxiesKey}: the address of the network is given by the proxy in front of the site.";
            return null;
        }

        return new WebSettings(api, publicBase, allowIndexing, tiles, pagesPerMinute, proxies, anyProxy, cdn);
    }

    private static bool TryReadProxies(string? text, out List<IPNetwork> proxies, out bool any)
    {
        proxies = [];
        any = false;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (string.Equals(text.Trim(), "any", StringComparison.OrdinalIgnoreCase))
        {
            any = true;
            return true;
        }

        return TryReadNetworks(text, proxies) && proxies.Count > 0;
    }

    // Addresses (one network each) and networks separated by commas.
    private static bool TryReadNetworks(string text, List<IPNetwork> networks)
    {
        foreach (string part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (IPAddress.TryParse(part, out IPAddress? address) && !part.Contains('/', StringComparison.Ordinal))
            {
                networks.Add(new IPNetwork(address, address.GetAddressBytes().Length * 8));
            }
            else if (IPNetwork.TryParse(part, out IPNetwork network))
            {
                networks.Add(network);
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsTileUrl(string text) =>
        text.Contains("{z}", StringComparison.Ordinal) && text.Contains("{x}", StringComparison.Ordinal) && text.Contains("{y}", StringComparison.Ordinal)
        && Uri.TryCreate(text, UriKind.Absolute, out Uri? url)
        && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);

    // An empty value is valid and gives null. The address is kept without a trailing slash, so that paths can be added.
    private static bool TryReadBaseUrl(string? text, out Uri? url)
    {
        url = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!Uri.TryCreate(text.Trim().TrimEnd('/'), UriKind.Absolute, out Uri? parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(parsed.Query) || !string.IsNullOrEmpty(parsed.Fragment))
        {
            return false;
        }

        url = parsed;
        return true;
    }
}
