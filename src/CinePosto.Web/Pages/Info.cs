using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Pages;

/// <summary>
/// The pages of text linked from the footer: how the site works, how to report an error, where the data comes from, and
/// privacy and cookies. Each page has its own file and address; they share this model, which knows them by their path.
/// </summary>
public sealed class InfoModel(CatalogClient catalog, Translations translations, WebSettings settings)
    : SitePageModel(catalog, translations, settings)
{
    /// <summary>The address of each page, with the entry of the footer it belongs to and the key of its title.</summary>
    public static readonly IReadOnlyDictionary<string, (string Section, string TitleKey)> Pages = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        ["/come-funziona"] = ("how", "info.howTitle"),
        ["/segnala-un-errore"] = ("report", "info.reportTitle"),
        ["/informazioni-sui-dati"] = ("data", "info.dataTitle"),
        ["/privacy-e-cookie"] = ("privacy", "info.privacyTitle"),
    };

    private string _section = string.Empty;

    public override string PageName => "info";

    public override string? Section => _section;

    /// <summary>The title of the page, also its heading.</summary>
    public string Heading { get; private set; } = string.Empty;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        (string section, string titleKey) = Pages[Request.Path.Value ?? string.Empty];
        _section = section;
        Heading = T[titleKey];
        Title = PageTitle(Heading);
    }
}
