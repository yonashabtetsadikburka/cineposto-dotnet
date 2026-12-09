using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Mvc;

namespace CinePosto.Web.Pages;

/// <summary>Every cinema, as a list (/js/cinema.js) or on a map (/js/mappa.js with <c>?vista=mappa</c>).</summary>
public sealed class CinemasModel(CatalogClient catalog, Translations translations, WebSettings settings)
    : SitePageModel(catalog, translations, settings)
{
    /// <summary>The value of <c>vista</c> that shows the map. Any other value shows the list.</summary>
    public const string MapView = "mappa";

    [BindProperty(SupportsGet = true, Name = "vista")]
    public string? View { get; set; }

    public bool IsMap => View == MapView;

    public override string PageName => IsMap ? "map" : "cinemas";

    public override string? Section => "cinema";

    protected override string CanonicalPath => IsMap ? $"/cinema?vista={MapView}" : "/cinema";

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        Title = PageTitle(T[IsMap ? "page.map" : "page.cinemas"]);
    }
}
