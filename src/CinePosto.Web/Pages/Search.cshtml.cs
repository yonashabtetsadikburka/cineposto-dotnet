using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Pages;

/// <summary>Search for films and cinemas, drawn by /js/cerca.js from the query <c>q</c>.</summary>
public sealed class SearchModel(CatalogClient catalog, Translations translations, WebSettings settings)
    : SitePageModel(catalog, translations, settings)
{
    public override string PageName => "search";

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        Title = PageTitle(T["page.search"]);
    }
}
