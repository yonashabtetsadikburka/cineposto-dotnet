using System.Net.Http.Headers;

namespace CinePosto.Web.Catalog;

/// <summary>
/// Forwards the read-only catalog requests of the browser to the Api, so that the scripts of the pages and the Api share
/// one origin (no CORS). Only the public catalog is forwarded: the admin endpoints are not reachable through the site.
/// </summary>
public static class ApiProxy
{
    /// <summary>Name of the HttpClient that the proxy uses.</summary>
    public const string ClientName = "api-proxy";

    /// <summary>Maps the forwarded routes. Every other address under /api is not found.</summary>
    public static IEndpointRouteBuilder MapApiProxy(this IEndpointRouteBuilder app)
    {
        foreach (string pattern in (string[])["/api/v1/cinemas", "/api/v1/cinemas/search", "/api/v1/films", "/api/v1/films/{slug}", "/api/v1/showings", "/api/v1/calendar"])
        {
            app.MapGet(pattern, ForwardAsync);
        }

        return app;
    }

    private static async Task ForwardAsync(HttpContext context, IHttpClientFactory clients)
    {
        // The body is the Api's, so no page should be written over a 404 that it sends.
        context.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>()?.Enabled = false;

        HttpClient http = clients.CreateClient(ClientName);
        string target = context.Request.Path.ToUriComponent().TrimStart('/') + context.Request.QueryString.ToUriComponent();
        using HttpRequestMessage request = new(HttpMethod.Get, target);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !context.RequestAborted.IsCancellationRequested))
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            context.Response.Headers.CacheControl = "no-store";
            await context.Response.WriteAsJsonAsync(new { code = "api_unavailable" }, context.RequestAborted);
            return;
        }

        using (response)
        {
            context.Response.StatusCode = (int)response.StatusCode;
            context.Response.ContentType = response.Content.Headers.ContentType?.ToString();
            context.Response.Headers.CacheControl = "no-cache";
            await using Stream body = await response.Content.ReadAsStreamAsync(context.RequestAborted);
            await body.CopyToAsync(context.Response.Body, context.RequestAborted);
        }
    }
}
