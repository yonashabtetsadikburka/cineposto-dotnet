using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Pages;

/// <summary>The home: the films of the day and the programme of each cinema.</summary>
public sealed class IndexModel(CatalogClient catalog, Translations translations, WebSettings settings)
    : SitePageModel(catalog, translations, settings)
{
    public override string PageName => "home";

    public override string? Section => "home";

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
    }
}
