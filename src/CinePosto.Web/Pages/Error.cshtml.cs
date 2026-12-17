using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Diagnostics;

namespace CinePosto.Web.Pages;

/// <summary>
/// The page of a request that went wrong: not found (404), data not available (503) or any other error. It is shown
/// in place of the page asked for, with its status code, so the address in the browser does not change.
/// </summary>
public sealed class ErrorModel(CatalogClient catalog, Translations translations, WebSettings settings)
    : SitePageModel(catalog, translations, settings)
{
    public override string PageName => "error";

    public string Heading { get; private set; } = string.Empty;

    public string Text { get; private set; } = string.Empty;

    public async Task OnGetAsync(int code, CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);

        // Opened directly (/errore/404) rather than in place of another page: the status is the one in the address.
        bool inPlaceOfAnother = HttpContext.Features.Get<IStatusCodeReExecuteFeature>() is not null
            || HttpContext.Features.Get<IExceptionHandlerPathFeature>() is not null;
        if (!inPlaceOfAnother)
        {
            Response.StatusCode = code is StatusCodes.Status500InternalServerError or StatusCodes.Status503ServiceUnavailable
                ? code
                : StatusCodes.Status404NotFound;
        }

        (string heading, string text) = Response.StatusCode switch
        {
            StatusCodes.Status404NotFound => ("page.notFound", "page.notFoundText"),
            StatusCodes.Status503ServiceUnavailable => ("page.unavailable", "page.unavailableText"),
            StatusCodes.Status429TooManyRequests => ("page.tooMany", "page.tooManyText"),
            _ => ("error.title", "error.unexpected"),
        };
        Heading = T[heading];
        Text = T[text];
        Title = PageTitle(Heading);
    }
}
