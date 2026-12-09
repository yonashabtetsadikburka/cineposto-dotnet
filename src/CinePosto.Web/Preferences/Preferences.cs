using CinePosto.Web.Texts;

namespace CinePosto.Web.Preferences;

/// <summary>
/// What the visitor chose: language, theme and city. Each is kept in its own cookie for a year, so the server draws the
/// page in the right language and theme from the first byte. Nothing else is stored, and nothing identifies the visitor.
/// </summary>
public sealed record SitePreferences(string Language, string Theme, string City)
{
    public const string LanguageCookie = "cp_lang";
    public const string ThemeCookie = "cp_theme";
    public const string CityCookie = "cp_city";

    public const string Dark = "dark";
    public const string Light = "light";

    /// <summary>Longest city name accepted. Real ones are far shorter.</summary>
    public const int MaxCityLength = 100;

    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(365);

    /// <summary>Reads the cookies. A missing or unknown value gives the default: Italian, dark, no city.</summary>
    public static SitePreferences Read(HttpRequest request)
    {
        string? language = request.Cookies[LanguageCookie];
        string? theme = request.Cookies[ThemeCookie];
        string city = request.Cookies[CityCookie] ?? string.Empty;
        return new SitePreferences(
            Translations.Languages.Contains(language) ? language! : Translations.DefaultLanguage,
            theme == Light ? Light : Dark,
            IsValidCity(city) ? city : string.Empty);
    }

    /// <summary>A city name the cookie may hold: short and without control characters. Empty means the whole region.</summary>
    public static bool IsValidCity(string? city) =>
        city is not null && city.Length <= MaxCityLength && !city.Any(char.IsControl);

    /// <summary>
    /// Handles the forms of the header (POST /preferenze): the fields <c>lingua</c>, <c>tema</c> and <c>citta</c>
    /// change only what they carry, and <c>ritorno</c> is the page to go back to. A value that is not valid is ignored.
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

        if (form.ContainsKey("citta"))
        {
            string city = form["citta"].ToString().Trim();
            if (city.Length == 0)
            {
                context.Response.Cookies.Delete(CityCookie, new CookieOptions { Path = "/" });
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

    private static void Append(HttpContext context, string name, string value, bool httpOnly)
    {
        context.Response.Cookies.Append(name, value, new CookieOptions
        {
            Path = "/",
            MaxAge = Lifetime,
            SameSite = SameSiteMode.Lax,
            HttpOnly = httpOnly,
            Secure = context.Request.IsHttps,
            IsEssential = true,
        });
    }
}
