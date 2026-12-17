using System.Globalization;
using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;
using StringWithQualityHeaderValue = Microsoft.Net.Http.Headers.StringWithQualityHeaderValue;

namespace CinePosto.Web.Preferences;

/// <summary>
/// What the visitor chose: language, theme and area (a city and a radius). Each is kept in its own cookie, so the server draws the page in the
/// right language and theme from the first byte, and measures distances from the right place. Nothing else is stored,
/// and nothing identifies the visitor.
/// </summary>
/// <remarks>
/// "Near me" stores no position: the browser sends it once, after the visitor asked for it and allowed it, and the
/// server keeps only the city with cinemas nearest to it. The cookie of the position that older versions wrote is
/// deleted at the next choice.
/// </remarks>
/// <param name="Language">One of the languages of the site.</param>
/// <param name="Theme"><see cref="Dark"/>, <see cref="Light"/> or <see cref="Auto"/>.</param>
/// <param name="City">The chosen city, or empty.</param>
/// <param name="Radius">The chosen radius of <see cref="SiteArea"/>, or null when the visitor has not chosen one.</param>
public sealed record SitePreferences(string Language, string Theme, string City, int? Radius = null)
{
    public const string LanguageCookie = "cp_lang";
    public const string ThemeCookie = "cp_theme";
    public const string CityCookie = "cp_city";

    /// <summary>How far around the city the area goes: a number of kilometres, or the whole region.</summary>
    public const string RadiusCookie = "cp_radius";

    /// <summary>The cinemas the visitor follows: their slugs, separated by dots. Nothing else.</summary>
    public const string FollowCookie = "cp_follow";

    /// <summary>Most cinemas that can be followed. Umbria has 26.</summary>
    public const int MaxFollowed = 40;

    /// <summary>The cookie where older versions kept the position of "near me". It is only deleted.</summary>
    public const string PositionCookie = "cp_pos";

    public const string Dark = "dark";
    public const string Light = "light";

    /// <summary>The theme of the device (<c>prefers-color-scheme</c>): the styles choose, so the server does not need to know it.</summary>
    public const string Auto = "auto";

    /// <summary>Longest city name accepted. Real ones are far shorter.</summary>
    public const int MaxCityLength = 100;

    /// <summary>How long a choice is remembered.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(365);

    /// <summary>
    /// Reads the cookies. A missing or unknown value gives the default: the language of the browser, dark, no city.
    /// </summary>
    public static SitePreferences Read(HttpRequest request)
    {
        string? language = request.Cookies[LanguageCookie];
        string? theme = request.Cookies[ThemeCookie];
        string city = request.Cookies[CityCookie] ?? string.Empty;
        return new SitePreferences(
            Translations.Languages.Contains(language) ? language! : BrowserLanguage(request.Headers.AcceptLanguage),
            theme is Light or Auto ? theme : Dark,
            IsValidCity(city) ? city : string.Empty,
            SiteArea.ParseRadius(request.Cookies[RadiusCookie]));
    }

    /// <summary>
    /// The language of the site that the browser likes most (<c>Accept-Language</c>), or Italian when it asks for none of
    /// them. Only for a visitor who has not chosen: it is not stored.
    /// </summary>
    public static string BrowserLanguage(IList<string?> header)
    {
        if (!StringWithQualityHeaderValue.TryParseList([.. header.OfType<string>()], out IList<StringWithQualityHeaderValue>? asked))
        {
            return Translations.DefaultLanguage;
        }

        // The sort is stable: with the same preference, the first one wins. "en-US" is English.
        return asked
            .Where(l => l.Quality is not 0)
            .OrderByDescending(l => l.Quality ?? 1)
            .Select(l => l.Value.ToString().Split('-')[0].ToLowerInvariant())
            .FirstOrDefault(Translations.Languages.Contains) ?? Translations.DefaultLanguage;
    }

    /// <summary>The slugs of the cinemas the visitor follows. Anything that is not a slug is left out.</summary>
    public static IReadOnlySet<string> ReadFollowed(HttpRequest request) =>
        new HashSet<string>(ParseFollowed(request.Cookies[FollowCookie]), StringComparer.Ordinal);

    /// <summary>The slugs of a value of the cookie, in order: at most <see cref="MaxFollowed"/>, each one at most once.</summary>
    public static IReadOnlyList<string> ParseFollowed(string? value) =>
        [.. (value ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries).Where(IsSlug).Distinct(StringComparer.Ordinal).Take(MaxFollowed)];

    /// <summary>A slug of a cinema: lowercase letters and digits in groups joined by single hyphens, at most 80 long.</summary>
    public static bool IsSlug(string? text) =>
        !string.IsNullOrEmpty(text) && text.Length <= 80 && text[0] != '-' && text[^1] != '-' && !text.Contains("--", StringComparison.Ordinal)
        && text.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    /// <summary>
    /// A position written as <c>lat,lon</c> with invariant decimals, rounded to two decimals; <see langword="null"/> for
    /// anything else, or a point off the Earth. Only read from the form of "near me", never stored.
    /// </summary>
    public static GeoPoint? ParsePosition(string? text)
    {
        string[] parts = (text ?? string.Empty).Split(',');
        return parts.Length == 2 && TryParseCoordinate(parts[0], 90, out double latitude) && TryParseCoordinate(parts[1], 180, out double longitude)
            ? new GeoPoint(latitude, longitude)
            : null;
    }

    private static bool TryParseCoordinate(string text, double limit, out double value)
    {
        bool parsed = double.TryParse(text.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
        value = Math.Round(value, 2);
        return parsed && double.IsFinite(value) && Math.Abs(value) <= limit;
    }

    /// <summary>A city name the cookie may hold: short and without control characters. Empty means no choice.</summary>
    public static bool IsValidCity(string? city) =>
        city is not null && city.Length <= MaxCityLength && !city.Any(char.IsControl);

    /// <summary>
    /// Handles the forms of the header (POST /preferenze): the fields <c>lingua</c>, <c>tema</c>, <c>citta</c> and
    /// <c>raggio</c>, and the pair <c>lat</c> and <c>lon</c> ("near me"), change only what they carry, and <c>ritorno</c>
    /// is the page to go back to. A position becomes the city with cinemas nearest to it: the position itself is neither stored nor logged. A
    /// value that is not valid is ignored, and so is a position when the cinemas cannot be read.
    /// </summary>
    /// <remarks>
    /// There is no anti-forgery token: another site could at most change the language, theme or area of a visitor. The
    /// cookies are SameSite=Lax, so a cross-site form post does not even carry them, and the redirect goes only to a
    /// page of this site.
    /// </remarks>
    public static async Task<IResult> SaveAsync(HttpContext context, CatalogClient catalog)
    {
        if (!context.Request.HasFormContentType)
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        IFormCollection form;
        try
        {
            form = await context.Request.ReadFormAsync(context.RequestAborted);
        }
        catch (Exception ex) when (ex is InvalidDataException or BadHttpRequestException)
        {
            // Larger than any form of the site (RequestLimits): only a request made by hand gets here. The error page
            // answers only GET, so it is not shown.
            context.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>()?.Enabled = false;
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }
        string language = form["lingua"].ToString();
        if (Translations.Languages.Contains(language))
        {
            Append(context, LanguageCookie, language, httpOnly: true);
        }

        string theme = form["tema"].ToString();
        if (theme is Dark or Light or Auto)
        {
            // Readable by the script, which switches the theme without reloading the page.
            Append(context, ThemeCookie, theme, httpOnly: false);
        }

        if (context.Request.Cookies.ContainsKey(PositionCookie))
        {
            Remove(context, PositionCookie);
        }

        if (ParsePosition($"{form["lat"]},{form["lon"]}") is GeoPoint point)
        {
            IReadOnlyList<CinemaInfo> cinemas = [];
            try
            {
                cinemas = await catalog.GetCinemasAsync(context.RequestAborted);
            }
            catch (CatalogUnavailableException)
            {
                // Without the cinemas there is no city to choose: the choice stays as it was.
            }

            if (Zone.NearestCity(cinemas, point) is string nearest && IsValidCity(nearest))
            {
                Append(context, CityCookie, nearest, httpOnly: true);
                if (SiteArea.ParseRadius(context.Request.Cookies[RadiusCookie]) == SiteArea.WholeRegion)
                {
                    // "Near me" is an area around a city: the whole region would hide what was just asked.
                    Remove(context, RadiusCookie);
                }
            }
        }
        else if (form.ContainsKey("citta"))
        {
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

        if (SiteArea.ParseRadius(form["raggio"].ToString()) is int radius)
        {
            Append(context, RadiusCookie, SiteArea.RadiusText(radius), httpOnly: true);
        }

        // "Segui" and "Smetti di seguire": one cinema at a time. The cookie keeps the order in which they were followed.
        string follow = form["segui"].ToString();
        string unfollow = form["nonseguire"].ToString();
        if (IsSlug(follow) || IsSlug(unfollow))
        {
            List<string> followed = [.. ParseFollowed(context.Request.Cookies[FollowCookie])];
            followed.Remove(unfollow);
            if (IsSlug(follow) && !followed.Contains(follow) && followed.Count < MaxFollowed)
            {
                followed.Add(follow);
            }

            if (followed.Count == 0)
            {
                Remove(context, FollowCookie);
            }
            else
            {
                Append(context, FollowCookie, string.Join('.', followed), httpOnly: true);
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
