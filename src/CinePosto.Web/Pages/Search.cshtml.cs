using CinePosto.Web.Catalog;
using CinePosto.Web.Search;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc;

namespace CinePosto.Web.Pages;

/// <summary>
/// Search for films, cities and cinemas, drawn here from the query <c>q</c>. The box of the header asks the handler
/// <c>suggest</c> for its first results, as JSON.
/// </summary>
public sealed class SearchModel(CatalogClient catalog, Translations translations, WebSettings settings)
    : SitePageModel(catalog, translations, settings)
{
    /// <summary>How many films, cities and cinemas the box of the header shows.</summary>
    public const int SuggestedFilms = 6;

    public const int SuggestedCities = 3;

    public const int SuggestedCinemas = 3;

    public override string PageName => "search";

    /// <summary>The query, trimmed.</summary>
    public string Query { get; private set; } = string.Empty;

    /// <summary>True when the query is long enough to search.</summary>
    public bool Searched { get; private set; }

    public IReadOnlyList<FilmInfo> Films { get; private set; } = [];

    public IReadOnlyList<FoundCity> FoundCities { get; private set; } = [];

    public IReadOnlyList<CinemaInfo> FoundCinemas { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(string? q, CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        Title = PageTitle(T["page.search"]);
        if (CatalogUnavailable)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        Query = SiteSearch.Clean(q);
        Searched = SiteSearch.Fold(Query).Length >= SiteSearch.MinQueryLength;
        if (!Searched)
        {
            return Page();
        }

        try
        {
            Films = SiteSearch.Films(await AllFilmsAsync(cancellationToken), Query, Culture);
        }
        catch (CatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        FoundCities = SiteSearch.Cities(Cinemas, Query, Culture);
        FoundCinemas = SiteSearch.Cinemas(Cinemas, Query, Culture);
        return Page();
    }

    /// <summary>
    /// The first results for the box of the header: <c>[{ href, title, image, detail, city }]</c>, in the language of
    /// the visitor. 503 when the Api does not answer.
    /// </summary>
    public async Task<IActionResult> OnGetSuggestAsync(string? q, CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        if (CatalogUnavailable)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        string query = SiteSearch.Clean(q);
        if (SiteSearch.Fold(query).Length < SiteSearch.MinQueryLength)
        {
            return new JsonResult(Array.Empty<object>());
        }

        IReadOnlyList<FilmInfo> films;
        try
        {
            films = SiteSearch.Films(await AllFilmsAsync(cancellationToken), query, Culture, SuggestedFilms);
        }
        catch (CatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        Response.Headers.CacheControl = "no-store";
        return new JsonResult(films
            .Select(f => new Suggestion(FilmUrl(f), f.Title, f.Poster, MinutesText(f), false))
            .Concat(SiteSearch.Cities(Cinemas, query, Culture, SuggestedCities)
                .Select(c => new Suggestion(c.Url, c.Name, null, CityText(c), true)))
            .Concat(SiteSearch.Cinemas(Cinemas, query, Culture, SuggestedCinemas)
                .Select(c => new Suggestion(CinemaUrl(c), c.Name, null, c.City, false))));
    }

    /// <summary>"126 min", or empty when the length is not known.</summary>
    public string MinutesText(FilmInfo film) => film.DurationMinutes is int minutes ? T.Format("film.minutes", ("n", minutes)) : string.Empty;

    /// <summary>"Provincia di Perugia, 3 cinema".</summary>
    public string CityText(FoundCity city)
    {
        ArgumentNullException.ThrowIfNull(city);
        return $"{T.Format("cinemas.province", ("name", city.Province))}, {T.Format("cinemas.count", ("count", city.CinemaCount))}";
    }

    public static string FilmUrl(FilmInfo film) => $"/film/{Uri.EscapeDataString(film.Slug)}";

    public static string CinemaUrl(CinemaInfo cinema) => $"/cinema/{Uri.EscapeDataString(cinema.Slug)}";

    private async Task<IReadOnlyList<FilmInfo>> AllFilmsAsync(CancellationToken cancellationToken) =>
        [.. (await Catalog.GetAllFilmsAsync(cancellationToken)).Select(f => f with { Title = DisplayTitle.Of(f.Title, Culture) })];

    /// <summary>One result of the box of the header. A city has the sign of a place instead of an image.</summary>
    public sealed record Suggestion(string Href, string Title, string? Image, string Detail, bool City);
}
