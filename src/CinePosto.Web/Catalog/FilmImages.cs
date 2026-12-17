namespace CinePosto.Web.Catalog;

/// <summary>
/// The images of the films, served by the site: <c>/immagini/{key}</c> forwards to the copy that the Api keeps. The pages
/// never load an image from another site. The key is the SHA-256 of the image, so an address always gives the same
/// image and the browser may keep it.
/// </summary>
public static class FilmImages
{
    /// <summary>Where the images are on the site.</summary>
    public const string PathPrefix = "/immagini/";

    /// <summary>How long a browser may keep an image: a week, and it never changes.</summary>
    public const string CacheControl = "public, max-age=604800, immutable";

    /// <summary>The address on the site of the image with the key, or null without a valid key.</summary>
    public static string? PathOf(string? key) => IsKey(key) ? PathPrefix + key : null;

    /// <summary>True for 64 lowercase hexadecimal digits, the only keys the Api gives.</summary>
    public static bool IsKey(string? key) =>
        key is { Length: 64 } && key.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>Maps <c>/immagini/{key}</c>.</summary>
    public static IEndpointRouteBuilder MapFilmImages(this IEndpointRouteBuilder app)
    {
        app.MapGet(PathPrefix + "{key}", ServeAsync);
        return app;
    }

    private static async Task ServeAsync(HttpContext context, IHttpClientFactory clients, string key)
    {
        // An image that is missing is an empty 404, not a page.
        context.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>()?.Enabled = false;
        if (!IsKey(key))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        HttpClient http = clients.CreateClient(ApiProxy.ClientName);
        HttpResponseMessage response;
        try
        {
            response = await http.GetAsync($"api/v1/images/{key}", HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !context.RequestAborted.IsCancellationRequested))
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            context.Response.Headers.CacheControl = "no-store";
            return;
        }

        using (response)
        {
            string? type = response.Content.Headers.ContentType?.MediaType;
            if (!response.IsSuccessStatusCode || type is null || !type.StartsWith("image/", StringComparison.Ordinal))
            {
                context.Response.StatusCode = response.StatusCode == System.Net.HttpStatusCode.NotFound
                    ? StatusCodes.Status404NotFound
                    : StatusCodes.Status502BadGateway;
                context.Response.Headers.CacheControl = "no-store";
                return;
            }

            context.Response.ContentType = type;
            context.Response.ContentLength = response.Content.Headers.ContentLength;
            context.Response.Headers.CacheControl = CacheControl;
            context.Response.Headers.XContentTypeOptions = "nosniff";
            await using Stream body = await response.Content.ReadAsStreamAsync(context.RequestAborted);
            await body.CopyToAsync(context.Response.Body, context.RequestAborted);
        }
    }
}
