using Microsoft.Extensions.Configuration;

namespace CinePosto.Web;

/// <summary>Settings of the web app, read from environment variables. Nothing here is secret.</summary>
public sealed record WebSettings(Uri ApiBaseUrl, Uri? PublicBaseUrl, bool AllowIndexing)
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

        return new WebSettings(api, publicBase, allowIndexing);
    }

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
