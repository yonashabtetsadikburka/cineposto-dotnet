using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc;

namespace CinePosto.Web.Pages;

/// <summary>One film and its showtimes, drawn by /js/film.js. An unknown slug is a real 404.</summary>
public sealed class FilmModel(CatalogClient catalog, Translations translations, WebSettings settings)
    : SitePageModel(catalog, translations, settings)
{
    /// <summary>Longest description written in the head of the page.</summary>
    public const int DescriptionLength = 160;

    public override string PageName => "film";

    public override string? Section => "films";

    public async Task<IActionResult> OnGetAsync(string slug, CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        FilmSummary? film;
        try
        {
            film = await Catalog.GetFilmAsync(slug, cancellationToken);
        }
        catch (CatalogUnavailableException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (film is null)
        {
            return NotFound();
        }

        Slug = film.Slug;
        Title = PageTitle(film.Title);
        Description = Shorten(film.Description);
        return Page();
    }

    /// <summary>The text cut at a word, with an ellipsis, when it is longer than <see cref="DescriptionLength"/>.</summary>
    internal static string? Shorten(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (flat.Length <= DescriptionLength)
        {
            return flat;
        }

        int cut = flat.LastIndexOf(' ', DescriptionLength - 1);
        return string.Concat(flat.AsSpan(0, cut > 0 ? cut : DescriptionLength - 1), "…");
    }
}
