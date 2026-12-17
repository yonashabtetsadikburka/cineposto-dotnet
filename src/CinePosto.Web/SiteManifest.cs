using CinePosto.Web.Preferences;
using CinePosto.Web.Texts;

namespace CinePosto.Web;

/// <summary>
/// The web app manifest (<c>/manifest.webmanifest</c>): what a phone or a computer needs to install the site as an app.
/// It is drawn here and not a file because its texts are in the language of the visitor.
/// </summary>
public static class SiteManifest
{
    public const string Path = "/manifest.webmanifest";

    /// <summary>
    /// The color of the page in a theme (<c>--bg</c> of <c>web/css/variables.css</c>), for the parts of the browser and
    /// of the system that cannot read the styles. The theme of the device is not known here: it gives the dark one.
    /// </summary>
    public static string PageColor(string theme) => theme == SitePreferences.Light ? "#F6F3EE" : "#0C0B0B";

    /// <summary>Maps <see cref="Path"/>.</summary>
    public static IEndpointRouteBuilder MapSiteManifest(this IEndpointRouteBuilder app)
    {
        app.MapGet(Path, Serve);
        return app;
    }

    private static IResult Serve(HttpContext context, Translations translations)
    {
        SitePreferences preferences = SitePreferences.Read(context.Request);
        string color = PageColor(preferences.Theme);
        context.Response.Headers.CacheControl = "no-cache";
        return Results.Json(
            new Dictionary<string, object>
            {
                ["id"] = "/",
                ["name"] = "CinePosto",
                ["short_name"] = "CinePosto",
                ["description"] = translations.For(preferences.Language)["app.description"],
                ["lang"] = preferences.Language,
                ["start_url"] = "/",
                ["scope"] = "/",
                ["display"] = "standalone",
                ["background_color"] = color,
                ["theme_color"] = color,
                ["icons"] = new[]
                {
                    Icon("icon-192.png", 192, "any"),
                    Icon("icon-512.png", 512, "any"),
                    // Android cuts this one into its own shape: the drawing stays in the middle, on a full ground.
                    Icon("icon-maskable-512.png", 512, "maskable"),
                },
            },
            contentType: "application/manifest+json");
    }

    private static Dictionary<string, string> Icon(string file, int size, string purpose) => new()
    {
        ["src"] = "/assets/icons/" + file,
        ["sizes"] = $"{size}x{size}",
        ["type"] = "image/png",
        ["purpose"] = purpose,
    };
}
