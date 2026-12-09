using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CinePosto.Web.Tests;

/// <summary>
/// The real web app on a free port of this machine, reading a fake Api that also runs here. No other network is used.
/// </summary>
public sealed class TestSite : IAsyncDisposable
{
    public const string KnownFilm = "nebbia-sul-lago";

    private readonly WebApplication _api;
    private readonly WebApplication _web;

    private TestSite(WebApplication api, WebApplication web, HttpClient client)
    {
        _api = api;
        _web = web;
        Client = client;
    }

    /// <summary>A client that keeps no cookies and follows no redirect, so each test sees exactly what the site sends.</summary>
    public HttpClient Client { get; }

    /// <summary>The cities of the fake Api.</summary>
    public static IReadOnlyList<string> Cities { get; } = ["Città di Castello", "Perugia"];

    /// <summary>
    /// Starts the fake Api and the site. With <paramref name="apiDown"/> the Api drops every connection without an
    /// answer, which the site sees as a network failure. (A closed port is not used: tests running in parallel could
    /// take it.)
    /// </summary>
    public static async Task<TestSite> StartAsync(bool apiDown = false, IDictionary<string, string?>? settings = null)
    {
        WebApplication api = await StartFakeApiAsync(apiDown);
        string apiUrl = AddressOf(api);

        Dictionary<string, string?> all = new()
        {
            ["CINEPOSTO_API_BASE_URL"] = apiUrl,
            ["WEB_ROOT"] = WebRoot(),
            ["urls"] = "http://127.0.0.1:0",
            ["Logging:LogLevel:Default"] = "Warning",
            ["Logging:LogLevel:Microsoft.AspNetCore"] = "Error",
        };
        foreach ((string key, string? value) in settings ?? new Dictionary<string, string?>())
        {
            all[key] = value;
        }

        WebApplication web = WebApp.Create([], all, out string? error) ?? throw new InvalidOperationException(error);
        await web.StartAsync();
        HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri(AddressOf(web)),
        };
        return new TestSite(api, web, client);
    }

    /// <summary>The web folder of the repository: the same static files and texts the image ships.</summary>
    public static string WebRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CinePosto.slnx")))
            {
                return Path.Combine(directory.FullName, "web");
            }
        }

        throw new InvalidOperationException("The repository root (CinePosto.slnx) was not found.");
    }

    public async Task<(HttpStatusCode Status, string Body, HttpResponseMessage Response)> GetAsync(string path, string? cookie = null)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        HttpResponseMessage response = await Client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _web.DisposeAsync();
        await _api.DisposeAsync();
    }

    private static string AddressOf(WebApplication app) =>
        app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

    // The Api as the site sees it: camelCase JSON, a code in every error body.
    private static async Task<WebApplication> StartFakeApiAsync(bool dropEveryConnection)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        WebApplication api = builder.Build();
        if (dropEveryConnection)
        {
            api.Run(context =>
            {
                context.Abort();
                return Task.CompletedTask;
            });
            await api.StartAsync();
            return api;
        }

        object[] cinemas =
        [
            new { slug = "cinema-castello", name = "Cinema Castello", city = "Città di Castello", address = "Via 1", region = "Umbria", latitude = 43.4, longitude = 12.2, website = (string?)null },
            new { slug = "uci-perugia", name = "UCI Cinemas Perugia", city = "Perugia", address = "Viale Centova, 1/D", region = "Umbria", latitude = 43.1, longitude = 12.3, website = "https://ucicinemas.it" },
        ];
        var film = new { id = 1, slug = KnownFilm, title = "Nebbia sul Lago", description = "Una trama <inventata> per i test.", genres = Array.Empty<string>() };

        api.MapGet("/api/v1/cinemas", () => cinemas);
        api.MapGet("/api/v1/films", () => new[] { film });
        api.MapGet("/api/v1/films/{slug}", (string slug) => slug == KnownFilm
            ? Results.Ok(film)
            : Results.Json(new { code = "film_not_found" }, statusCode: StatusCodes.Status404NotFound));
        api.MapGet("/api/v1/showings", (HttpRequest request) => new[] { new { query = request.QueryString.Value } });
        api.MapGet("/api/v1/admin/dataset-info", () => new { cinemas = 2, films = 1, showings = 0 });
        await api.StartAsync();
        return api;
    }
}
