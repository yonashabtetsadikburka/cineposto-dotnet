namespace CinePosto.Web;

/// <summary>
/// The security headers of every answer of the site. The policy lists what the pages really load: the files of the
/// site, the map tiles (OpenStreetMap unless <see cref="WebSettings.MapTileUrlKey"/> names another server) and, after
/// "Riproduci", the player of youtube-nocookie.com. A new source that a page needs has to be added here, or the browser
/// blocks it.
/// </summary>
public static class SecurityHeaders
{
    /// <summary>
    /// The content security policy. No inline script or style: the only inline scripts are the JSON-LD of the film and
    /// cinema pages, which browsers do not run. Images may be <c>data:</c> URLs, which Leaflet uses for an empty image,
    /// and come from the server of the map tiles. The form of the reminder may lead to Google Calendar, where the server
    /// sends it. No page of another site may show the site in a frame.
    /// </summary>
    public static string ContentSecurityPolicy(string mapTileUrl) =>
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self'; " +
        $"img-src 'self' data: {new Uri(mapTileUrl).GetLeftPart(UriPartial.Authority)}; " +
        "font-src 'self'; " +
        "connect-src 'self'; " +
        "frame-src https://www.youtube-nocookie.com; " +
        "worker-src 'self'; " +
        "manifest-src 'self'; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self' https://calendar.google.com; " +
        "frame-ancestors 'none'";

    /// <summary>
    /// The features no page uses are turned off; the position is asked only by the site, after the visitor chooses
    /// "Usa la mia posizione". The features of the player of YouTube are left as the browser gives them.
    /// </summary>
    public const string PermissionsPolicy = "camera=(), microphone=(), payment=(), usb=(), geolocation=(self)";

    /// <summary>
    /// HTTPS only, for a year. Browsers ignore it on an HTTP answer, so it changes nothing on a local run. No
    /// includeSubDomains: the domain of the site is not chosen yet, and its other names are not ours to decide.
    /// </summary>
    public const string StrictTransportSecurity = "max-age=31536000";

    /// <summary>Adds the headers to an answer; <paramref name="contentSecurityPolicy"/> is made once, at the start.</summary>
    public static void AddTo(IHeaderDictionary headers, string contentSecurityPolicy)
    {
        ArgumentNullException.ThrowIfNull(headers);
        headers.ContentSecurityPolicy = contentSecurityPolicy;
        // For the browsers that do not read frame-ancestors.
        headers.XFrameOptions = "DENY";
        headers["Permissions-Policy"] = PermissionsPolicy;
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers.StrictTransportSecurity = StrictTransportSecurity;
    }
}
