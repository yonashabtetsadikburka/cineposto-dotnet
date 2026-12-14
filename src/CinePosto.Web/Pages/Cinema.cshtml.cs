using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc;

namespace CinePosto.Web.Pages;

/// <summary>One cinema and its programme, drawn by /js/cinema.js. An unknown slug is a real 404.</summary>
public sealed class CinemaModel(CatalogClient catalog, Translations translations, WebSettings settings)
    : SitePageModel(catalog, translations, settings)
{
    public override string PageName => "cinema";

    public override string? Section => "cinema";

    public async Task<IActionResult> OnGetAsync(string slug, CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        if (CatalogUnavailable)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        CinemaInfo? cinema = Cinemas.FirstOrDefault(c => string.Equals(c.Slug, slug, StringComparison.Ordinal));
        if (cinema is null)
        {
            return NotFound();
        }

        Slug = cinema.Slug;
        Title = PageTitle(cinema.Name);
        Description = T.Format(cinema.ShowtimesElsewhere is null ? "page.cinemaDescription" : "page.cinemaDescriptionNoTimes", ("name", cinema.Name), ("city", cinema.City));
        return Page();
    }
}
