using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Pages;

/// <summary>Every film showing on the chosen day, drawn by /js/films.js.</summary>
public sealed class FilmsModel(CatalogClient catalog, Translations translations, WebSettings settings)
    : SitePageModel(catalog, translations, settings)
{
    public override string PageName => "films";

    public override string? Section => "films";

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        Title = PageTitle(T["page.films"]);
    }
}
