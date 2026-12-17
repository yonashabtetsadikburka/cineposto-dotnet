using System.Globalization;
using System.Threading.RateLimiting;
using CinePosto.Web.Catalog;
using CinePosto.Web.Preferences;
using CinePosto.Web.Texts;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.RateLimiting;

namespace CinePosto.Web;

/// <summary>
/// How much one visitor may ask of the site. Each address (IP) has a bucket per kind of request, which refills at a
/// steady rate: pages, data (the suggestions of the search and the Api of the map), images of the films, and forms. A
/// visitor that empties a bucket gets 429 with Retry-After until it refills. The static files, the health check and
/// the error page are not counted. The bodies of requests are small: the only form sent to the site is the one of the
/// preferences.
/// </summary>
/// <remarks>
/// The address is the one of the connection. Behind a proxy (Azure Container Apps) it is the proxy's, so every visitor
/// would share one bucket: the address forwarded by the proxy has to be read before the site is published.
/// </remarks>
public static class RequestLimits
{
    /// <summary>The largest body of a request, in bytes.</summary>
    public const long MaxBodyBytes = 16 * 1024;

    /// <summary>The most fields of a form.</summary>
    public const int MaxFormValues = 32;

    /// <summary>The kinds of requests, each with its own bucket.</summary>
    public enum Kind
    {
        Page,
        Data,
        Image,
        Form,
    }

    /// <summary>
    /// The kind of a request, or null when it is not counted. Static files never get here: they are served before.
    /// </summary>
    public static Kind? KindOf(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        PathString path = request.Path;
        if (path.StartsWithSegments("/health") || path.StartsWithSegments("/errore") || path.StartsWithSegments(SiteManifest.Path))
        {
            return null;
        }

        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            return Kind.Form;
        }

        if (path.StartsWithSegments(FilmImages.PathPrefix.TrimEnd('/')))
        {
            return Kind.Image;
        }

        if (path.StartsWithSegments("/api") || (path.StartsWithSegments("/cerca") && request.Query.ContainsKey("handler")))
        {
            return Kind.Data;
        }

        return Kind.Page;
    }

    /// <summary>
    /// The bucket of a kind for <paramref name="pagesPerMinute"/>: as many pages at once, then one every
    /// 60/<paramref name="pagesPerMinute"/> seconds. Data has half the burst at the same rate, images five times as much
    /// (a page shows dozens), forms a third.
    /// </summary>
    public static TokenBucketRateLimiterOptions BucketOf(Kind kind, int pagesPerMinute)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pagesPerMinute, 3);
        (int burst, int perMinute) = kind switch
        {
            Kind.Data => (pagesPerMinute / 2, pagesPerMinute),
            Kind.Image => (pagesPerMinute * 5, pagesPerMinute * 5),
            Kind.Form => (pagesPerMinute / 3, pagesPerMinute / 3),
            _ => (pagesPerMinute, pagesPerMinute),
        };
        return new TokenBucketRateLimiterOptions
        {
            TokenLimit = burst,
            TokensPerPeriod = 1,
            ReplenishmentPeriod = TimeSpan.FromTicks(TimeSpan.TicksPerMinute / perMinute),
            QueueLimit = 0,
            AutoReplenishment = true,
        };
    }

    /// <summary>Adds the limiter and the limits of the requests.</summary>
    public static void AddTo(WebApplicationBuilder builder, int pagesPerMinute)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = MaxBodyBytes);
        builder.Services.Configure<FormOptions>(form =>
        {
            form.ValueCountLimit = MaxFormValues;
            form.KeyLengthLimit = 64;
            form.ValueLengthLimit = 4096;
            form.MultipartBodyLengthLimit = MaxBodyBytes;
        });
        builder.Services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                if (KindOf(context.Request) is not Kind kind)
                {
                    return RateLimitPartition.GetNoLimiter(string.Empty);
                }

                string address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetTokenBucketLimiter($"{kind}:{address}", _ => BucketOf(kind, pagesPerMinute));
            });
            limiter.OnRejected = RejectAsync;
        });
    }

    // A page asked too often gets the error page (Pages/Error), in the language of the visitor. A form gets the text
    // alone: the error page answers only GET.
    private static async ValueTask RejectAsync(OnRejectedContext rejected, CancellationToken cancellationToken)
    {
        HttpContext context = rejected.HttpContext;
        TimeSpan wait = rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter) ? retryAfter : TimeSpan.FromSeconds(1);
        context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        context.Response.Headers.CacheControl = "no-store";
        if (HttpMethods.IsGet(context.Request.Method))
        {
            return;
        }

        context.Features.Get<IStatusCodePagesFeature>()?.Enabled = false;
        Translator texts = context.RequestServices.GetRequiredService<Translations>().For(SitePreferences.Read(context.Request).Language);
        context.Response.ContentType = "text/plain; charset=utf-8";
        await context.Response.WriteAsync(texts["page.tooManyText"], cancellationToken);
    }
}
