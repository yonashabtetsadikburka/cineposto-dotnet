using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Pages;

/// <summary>
/// The page for "no connection". The service worker (<c>web/sw.js</c>) keeps a copy and shows it in place of a page that
/// it has not saved today.
/// </summary>
public sealed class OfflineModel(CatalogClient catalog, Translations translations, WebSettings settings)
    : SitePageModel(catalog, translations, settings)
{
    public override string PageName => "offline";

    /// <summary>Nobody looks for this page.</summary>
    public override bool AllowIndexing => false;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        // The copy can be shown on a later day, when "updated today" would be false.
        FooterUpdated = null;
        Title = PageTitle(T["offline.title"]);
    }
}
