using CinePosto.Web.Catalog;
using CinePosto.Web.Home;
using CinePosto.Web.Preferences;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CinePosto.Web.Pages;

/// <summary>
/// What every page shares: the preferences of the visitor, the texts of their language, the cities of the header and
/// the head of the document (title, description, canonical link). The layout reads it from the model of the page.
/// </summary>
public abstract class SitePageModel(CatalogClient catalog, Translations translations, WebSettings settings) : PageModel
{
    /// <summary>Language, theme and city of the visitor.</summary>
    public SitePreferences Preferences { get; private set; } = new(Translations.DefaultLanguage, SitePreferences.Dark, string.Empty);

    /// <summary>The texts in the language of the visitor.</summary>
    public Translator T { get; private set; } = translations.For(Translations.DefaultLanguage);

    /// <summary>The cities that have a cinema, in alphabetical order. Empty when the Api could not be read.</summary>
    public IReadOnlyList<string> Cities { get; private set; } = [];

    /// <summary>The chosen city, when it still has a cinema; empty for the whole region or a position.</summary>
    public string City => Cities.Contains(Preferences.City, StringComparer.Ordinal) ? Preferences.City : string.Empty;

    /// <summary>True when the visitor chose "near me" and the position is known.</summary>
    public bool NearMe => Preferences.Position is not null;

    /// <summary>
    /// Where distances are measured from: the position of the visitor, else the middle of the cinemas of the chosen city,
    /// else nowhere (no distance is shown).
    /// </summary>
    public GeoPoint? ReferencePoint
    {
        get
        {
            if (Preferences.Position is GeoPoint position)
            {
                return position;
            }

            List<CinemaInfo> inCity = [.. Cinemas.Where(c => City.Length > 0 && string.Equals(c.City, City, StringComparison.Ordinal))];
            return inCity.Count == 0 ? null : new GeoPoint(inCity.Average(c => c.Latitude), inCity.Average(c => c.Longitude));
        }
    }

    /// <summary>What the location control of the header says: "near me", the city, or the region.</summary>
    public string LocationLabel => NearMe ? T["topbar.nearMe"] : City.Length > 0 ? City : T["topbar.allRegionShort"];

    /// <summary>The culture of the language of the visitor, for names of days and for sorting.</summary>
    public System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.GetCultureInfo(Preferences.Language == "en" ? "en-GB" : "it-IT");

    /// <summary>Which script draws the content (<c>data-page</c> of the body).</summary>
    public abstract string PageName { get; }

    /// <summary>The entry of the main menu that this page belongs to, or <see langword="null"/>.</summary>
    public virtual string? Section => null;

    /// <summary>The slug of the film or cinema of the page, for the script (<c>data-slug</c> of the body).</summary>
    public string? Slug { get; protected set; }

    /// <summary>The title of the document.</summary>
    public string Title { get; protected set; } = string.Empty;

    /// <summary>The description of the document; the one of the site when the page has none.</summary>
    public string? Description { get; protected set; }

    /// <summary>Search engines may index the page: only when the settings allow it, and only a page that was found.</summary>
    public bool AllowIndexing => settings.AllowIndexing && Response.StatusCode == StatusCodes.Status200OK;

    /// <summary>The canonical address of the page, without its query, or <see langword="null"/> without a public address.</summary>
    public string? CanonicalUrl => settings.PublicBaseUrl is null || Response.StatusCode != StatusCodes.Status200OK
        ? null
        : settings.PublicBaseUrl.ToString().TrimEnd('/') + CanonicalPath;

    /// <summary>The path that the canonical link names. Pages whose query changes the content override it.</summary>
    protected virtual string CanonicalPath => Request.Path.ToUriComponent();

    /// <summary>The address of this page, escaped: where the forms of the header come back to.</summary>
    public string ReturnUrl => Request.Path.ToUriComponent() + Request.QueryString.ToUriComponent();

    /// <summary>The catalog of the Api.</summary>
    protected CatalogClient Catalog { get; } = catalog;

    /// <summary>The cinemas read by <see cref="PrepareAsync"/>; empty when the Api could not be read.</summary>
    protected IReadOnlyList<CinemaInfo> Cinemas { get; private set; } = [];

    /// <summary>True when the Api could not be read while preparing the page.</summary>
    protected bool CatalogUnavailable { get; private set; }

    /// <summary>
    /// What a ticket says without its state, for screen readers ("20:30, lingua originale, 3D, Sala 4"). The script adds
    /// the state, which changes while the page is open.
    /// </summary>
    public string TicketBase(Ticket ticket)
    {
        List<string> parts = [ticket.Time];
        if (ticket.Language == "VO")
        {
            parts.Add(T["ticket.vo"]);
        }
        else if (ticket.Language == "ITA")
        {
            parts.Add(T["ticket.italian"]);
        }

        if (ticket.Format is not null)
        {
            parts.Add(ticket.Format);
        }

        if (ticket.Room is not null)
        {
            parts.Add(ticket.Room);
        }

        return string.Join(", ", parts);
    }

    /// <summary>The full name of a ticket: what it says, then its state.</summary>
    public string TicketLabel(Ticket ticket) => ticket.State switch
    {
        TicketState.Next => $"{TicketBase(ticket)}, {T["ticket.next"]}",
        TicketState.Past => $"{TicketBase(ticket)}, {T["ticket.past"]}",
        _ => TicketBase(ticket),
    };

    /// <summary>The distance as the cards write it: one decimal under 10 km, whole kilometres above.</summary>
    public string Distance(double km) =>
        T.Format("home.distance", ("km", km < 10 ? km.ToString("0.0", Culture) : Math.Round(km).ToString("0", Culture)));

    /// <summary>A title of the form "Page — CinePosto".</summary>
    protected string PageTitle(string page) => T.Format("page.titleFormat", ("page", page));

    /// <summary>
    /// Reads the preferences and the cinemas. A page still draws when the Api is down: the header then offers only the
    /// whole region, and the script of the page shows the error.
    /// </summary>
    protected async Task PrepareAsync(CancellationToken cancellationToken)
    {
        Preferences = SitePreferences.Read(Request);
        T = translations.For(Preferences.Language);
        Title = T["app.title"];
        try
        {
            Cinemas = await Catalog.GetCinemasAsync(cancellationToken);
        }
        catch (CatalogUnavailableException)
        {
            CatalogUnavailable = true;
        }

        Cities = [.. Cinemas.Select(c => c.City).Where(c => !string.IsNullOrEmpty(c)).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Create(Culture, ignoreCase: false))];
    }
}
