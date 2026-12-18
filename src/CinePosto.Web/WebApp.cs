using CinePosto.Web.Catalog;
using CinePosto.Web.Cinemas;
using CinePosto.Web.Preferences;
using CinePosto.Web.Texts;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.WebEncoders;

namespace CinePosto.Web;

/// <summary>Builds the web app. The tests build it the same way, on a free port and against a fake Api.</summary>
public static class WebApp
{
    /// <summary>How long a request to the Api may take before the page gives up.</summary>
    public static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Builds the app, or returns <see langword="null"/> and an error message when a setting is missing or wrong.
    /// <paramref name="settings"/> adds configuration values, which win over the environment.
    /// <paramref name="configureServices"/> runs last, so a test can replace a service (the clock, for example).
    /// </summary>
    public static WebApplication? Create(
        string[] args,
        IDictionary<string, string?>? settings,
        out string? error,
        Action<IServiceCollection>? configureServices = null)
    {
        // WEB_ROOT points to the folder of the static files, such as web/ in the repository; the image copies them to
        // wwwroot. The application name keeps the pages discoverable when another assembly (a test) starts the app.
        string? webRoot = settings?.TryGetValue("WEB_ROOT", out string? fromSettings) == true ? fromSettings : Environment.GetEnvironmentVariable("WEB_ROOT");
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ApplicationName = typeof(WebApp).Assembly.GetName().Name,
            WebRootPath = string.IsNullOrWhiteSpace(webRoot) ? null : Path.GetFullPath(webRoot),
        });
        if (settings is not null)
        {
            builder.Configuration.AddInMemoryCollection(settings);
        }

        WebSettings? web = WebSettings.Read(builder.Configuration, out error);
        if (web is null)
        {
            return null;
        }

        string webRootPath = builder.Environment.WebRootPath;
        if (string.IsNullOrEmpty(webRootPath) || !File.Exists(Path.Combine(webRootPath, "i18n", "it.json")))
        {
            error = "The web root has no i18n/it.json. Set WEB_ROOT to the web folder of the repository.";
            return null;
        }

        Uri apiBase = new(web.ApiBaseUrl.ToString().TrimEnd('/') + "/");
        builder.Services.AddSingleton(web);
        builder.Services.AddSingleton(Translations.Load(webRootPath));
        StaticAssets assets = StaticAssets.FromFolder(webRootPath);
        builder.Services.AddSingleton(assets);
        builder.Services.AddMemoryCache();
        // Pages, styles, scripts and data are compressed; images already are. Also over HTTPS: the pages carry no secret
        // (no token, no cookie value) that an attacker could guess from the size of a compressed answer.
        builder.Services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = [.. ResponseCompressionDefaults.MimeTypes, "image/svg+xml", "application/manifest+json", "text/calendar"];
        });
        // The Api is an internal service: its requests never go through a proxy. Without this, the first request of the
        // app waits for the proxy of the system to be detected, which on Windows can take as long as the timeout.
        static HttpMessageHandler Direct() => new SocketsHttpHandler { UseProxy = false };
        builder.Services.AddHttpClient<CatalogClient>(http =>
        {
            http.BaseAddress = apiBase;
            http.Timeout = ApiTimeout;
        }).ConfigurePrimaryHttpMessageHandler(Direct);
        builder.Services.AddHttpClient(ApiProxy.ClientName, http =>
        {
            http.BaseAddress = apiBase;
            http.Timeout = ApiTimeout;
        }).ConfigurePrimaryHttpMessageHandler(Direct);
        builder.Services.Configure<RouteOptions>(options => options.ConstraintMap.Add(ItalianRegions.ConstraintName, typeof(ItalianRegions)));
        builder.Services.AddRazorPages(options => options.Conventions.AddPageRoute(
            "/Cinemas", $"/cinema/{{regione:{ItalianRegions.ConstraintName}}}/{{provincia?}}/{{citta?}}"));
        // The pages are UTF-8: letters such as à and — are written as they are; only the characters of HTML are escaped.
        builder.Services.Configure<WebEncoderOptions>(options => options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));
        builder.Services.AddHealthChecks();
        RequestLimits.AddTo(builder, web.PageRequestsPerMinute);
        // "Now" comes from this clock: the states of the start times depend on it.
        builder.Services.AddSingleton(TimeProvider.System);
        configureServices?.Invoke(builder.Services);

        WebApplication app = builder.Build();

        UseForwardedHeaders(app, web);
        app.UseResponseCompression();
        app.UseExceptionHandler("/errore/500");
        app.UseStatusCodePagesWithReExecute("/errore/{0}");
        string contentSecurityPolicy = SecurityHeaders.ContentSecurityPolicy(web.MapTileUrl);
        app.Use((context, next) =>
        {
            assets.Strip(context);
            return next(context);
        });
        app.Use((context, next) =>
        {
            IHeaderDictionary headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            SecurityHeaders.AddTo(headers, contentSecurityPolicy);
            // The map tiles of OpenStreetMap need a Referer: the origin of the site is enough.
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            if (!web.AllowIndexing)
            {
                headers["X-Robots-Tag"] = "noindex";
            }

            // The tests of the scripts live next to them in web/ but are not part of the site.
            if (context.Request.Path.StartsWithSegments("/tests", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }

            return next(context);
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(webRootPath),
            // A file of the current version, under /v/{version}/, is kept for a year: a new version has a new address.
            // At its plain address it is checked on every load (it carries an ETag), so it is never out of date.
            OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = StaticAssets.CacheControlOf(context.Context),
        });

        // Only files live under /v/{version}/: a page or an unknown file there is not found.
        app.Use((context, next) =>
        {
            if (StaticAssets.IsVersioned(context))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }

            return next(context);
        });

        // After the static files, which are not counted.
        app.UseRateLimiter();
        app.MapHealthChecks("/health");
        app.MapApiProxy();
        app.MapFilmImages();
        app.MapSiteManifest();
        app.MapPost("/preferenze", (Delegate)SitePreferences.SaveAsync);
        app.MapRazorPages();
        return app;
    }

    // Behind a trusted proxy, the address of the visitor (for the request limits) and the scheme (HTTPS, for Secure
    // cookies) are the ones the proxy forwards. Only the last address is taken: the one the proxy added, not one that
    // the visitor wrote.
    private static void UseForwardedHeaders(WebApplication app, WebSettings web)
    {
        if (!web.TrustAnyProxy && web.TrustedProxies is not { Count: > 0 })
        {
            return;
        }

        ForwardedHeadersOptions options = new()
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1,
        };
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (System.Net.IPNetwork network in web.TrustedProxies ?? [])
        {
            options.KnownIPNetworks.Add(network);
        }

        app.UseForwardedHeaders(options);
        if (web.CdnNetworks is { Count: > 0 } cdn)
        {
            app.Use((context, next) =>
            {
                VisitorBehindCdn(context, cdn);
                return next(context);
            });
        }
    }

    // The proxy gave the address that reached it. When that is a node of the content delivery network, the visitor is
    // the address before it, which the network added; X-Forwarded-For keeps only the entries the proxy did not use.
    // Anyone who reaches the proxy without the network is the last address himself, so he cannot pass for another.
    internal static void VisitorBehindCdn(HttpContext context, IReadOnlyList<System.Net.IPNetwork> cdn)
    {
        System.Net.IPAddress? node = context.Connection.RemoteIpAddress;
        if (node is null)
        {
            return;
        }

        System.Net.IPAddress plain = node.IsIPv4MappedToIPv6 ? node.MapToIPv4() : node;
        if (!cdn.Any(network => network.Contains(plain)))
        {
            return;
        }

        string? last = string.Join(',', context.Request.Headers["X-Forwarded-For"].ToArray())
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault();
        if (last is not null
            && (System.Net.IPAddress.TryParse(last, out System.Net.IPAddress? visitor)
                || (System.Net.IPEndPoint.TryParse(last, out System.Net.IPEndPoint? endPoint) && (visitor = endPoint.Address) is not null)))
        {
            context.Connection.RemoteIpAddress = visitor;
        }
    }
}
