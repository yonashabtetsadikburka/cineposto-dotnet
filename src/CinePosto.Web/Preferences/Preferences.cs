using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Preferences;

/// <summary>
/// What the visitor chose: language, theme, and a city or a position. Each is kept in its own cookie, so the server draws
/// the page in the right language and theme from the first byte, and measures distances from the right place. Nothing
/// else is stored, and nothing identifies the visitor.
/// </summary>
/// <remarks>
/// The position is stored only after the visitor asked for "near me" and the browser asked them for consent. It is
/// rounded to two decimals (about 1 km), kept for 30 days, and removed as soon as a city is chosen.
/// </remarks>
public sealed record SitePreferences(string Language, string Theme, string City, GeoPoint? Position = null)
{
    public const string LanguageCookie = "cp_lang";
    public const string ThemeCookie = "cp_theme";
    public const string CityCookie = "cp_city";
    public const string PositionCookie = "cp_pos";

    /// <summary>The value of the "near me" option of the city list: it is not a city, and changes nothing by itself.</summary>
    public const string NearMeValue = "__vicino";

    public const string Dark = "dark";
    public const string Light = "light";

    /// <summary>Longest city name accepted. Real ones are far shorter.</summary>
    public const int MaxCityLength = 100;

    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(365);
    private static readonly TimeSpan PositionLifetime = TimeSpan.FromDays(30);

    /// <summary>Reads the cookies. A missing or unknown value gives the default: Italian, dark, no city, no position.</summary>
    public static SitePreferences Read(HttpRequest request)
    {
        string? language = request.Cookies[LanguageCookie];
        string? theme = request.Cookies[ThemeCookie];
        string city = request.Cookies[CityCookie] ?? string.Empty;
        GeoPoint? position = ParsePosition(request.Cookies[PositionCookie]);
        return new SitePreferences(
            Translations.Languages.Contains(language) ? language! : Translations.DefaultLanguage,
            theme == Light ? Light : Dark,
            position is null && IsValidCity(city) ? city : string.Empty,
            position);
    }

    /// <summary>
    /// A position written as <c>lat,lon</c> with invariant decimals, rounded to two decimals; <see langword="null"/> for
    /// anything else, or a point off the Earth.
    /// </summary>
    public static GeoPoint? ParsePosition(string? text)
    {
        string[] parts = (text ?? string.Empty).Split(',');
        return parts.Length == 2 && TryParseCoordinate(parts[0], 90, out double latitude) && TryParseCoordinate(parts[1], 180, out double longitude)
            ? new GeoPoint(latitude, longitude)
            : null;
    }

    /// <summary>The position as the cookie writes it, rounded to two decimals.</summary>
    public static string FormatPosition(GeoPoint position) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(position.Latitude, 2):0.##},{Math.Round(position.Longitude, 2):0.##}");

    private static bool TryParseCoordinate(string text, double limit, out double value)
    {
        bool parsed = double.TryParse(text.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
        value = Math.Round(value, 2);
        return parsed && double.IsFinite(value) && Math.Abs(value) <= limit;
    }

    /// <summary>A city name the cookie may hold: short and without control characters. Empty means the whole region.</summary>
    public static bool IsValidCity(string? city) =>
        city is not null && city.Length <= MaxCityLength && !city.Any(char.IsControl);

    /// <summary>
    /// Handles the forms of the header (POST /preferenze): the fields <c>lingua</c>, <c>tema</c> and <c>citta</c>, and the
    /// pair <c>lat</c> and <c>lon</c> ("near me"), change only what they carry, and <c>ritorno</c> is the page to go back
    /// to. A city and a position exclude each other: choosing one removes the other. A value that is not valid is ignored.
    /// </summary>
    /// <remarks>
    /// There is no anti-forgery token: another site could at most change the language, theme or city of a visitor. The
    /// cookies are SameSite=Lax, so a cross-site form post does not even carry them, and the redirect goes only to a
    /// page of this site.
    /// </remarks>
    public static async Task<IResult> SaveAsync(HttpContext context)
    {
        if (!context.Request.HasFormContentType)
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
        string language = form["lingua"].ToString();
        if (Translations.Languages.Contains(language))
        {
            Append(context, LanguageCookie, language, httpOnly: true);
        }

        string theme = form["tema"].ToString();
        if (theme is Dark or Light)
        {
            // Readable by the script, which switches the theme without reloading the page.
            Append(context, ThemeCookie, theme, httpOnly: false);
        }

        GeoPoint? position = ParsePosition($"{form["lat"]},{form["lon"]}");
        if (position is GeoPoint point)
        {
            context.Response.Cookies.Append(PositionCookie, FormatPosition(point), Options(context, PositionLifetime, httpOnly: true));
            Remove(context, CityCookie);
        }
        else if (form.ContainsKey("citta") && form["citta"] != NearMeValue)
        {
            Remove(context, PositionCookie);
            string city = form["citta"].ToString().Trim();
            if (city.Length == 0)
            {
                Remove(context, CityCookie);
            }
            else if (IsValidCity(city))
            {
                Append(context, CityCookie, city, httpOnly: true);
            }
        }

        // 303: the browser follows with a GET, so reloading the page does not post the form again.
        context.Response.Headers.Location = LocalOrHome(form["ritorno"].ToString());
        return Results.StatusCode(StatusCodes.Status303SeeOther);
    }

    /// <summary>
    /// The address itself when it is a path of this site (<c>/film/x?y</c>), else the home. Rejected: other sites
    /// (<c>https://...</c>), protocol-relative addresses (<c>//host</c>, <c>/\host</c>), and anything that is not
    /// printable ASCII: the pages write their own address escaped, and a header cannot carry other characters.
    /// </summary>
    public static string LocalOrHome(string? url)
    {
        if (string.IsNullOrEmpty(url) || url[0] != '/' || url.Any(c => c is <= ' ' or > '~'))
        {
            return "/";
        }

        return url.Length > 1 && (url[1] == '/' || url[1] == '\\') ? "/" : url;
    }

    private static void Remove(HttpContext context, string name) =>
        context.Response.Cookies.Delete(name, Options(context, TimeSpan.Zero, httpOnly: true));

    private static void Append(HttpContext context, string name, string value, bool httpOnly) =>
        context.Response.Cookies.Append(name, value, Options(context, Lifetime, httpOnly));

    private static CookieOptions Options(HttpContext context, TimeSpan lifetime, bool httpOnly) => new()
    {
        Path = "/",
        MaxAge = lifetime,
        SameSite = SameSiteMode.Lax,
        HttpOnly = httpOnly,
        Secure = context.Request.IsHttps,
        IsEssential = true,
    };
}
