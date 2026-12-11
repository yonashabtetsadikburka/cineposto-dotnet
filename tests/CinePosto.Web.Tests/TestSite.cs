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

    /// <summary>The day of the data of the fake Api.</summary>
    public static readonly DateOnly Day = new(2026, 9, 22);

    /// <summary>
    /// "Now" for the site, unless a test gives another: 14:37 in Rome on <see cref="Day"/> (12:37 UTC, summer time), as
    /// in the mockup.
    /// </summary>
    public static readonly DateTimeOffset DefaultNow = new(2026, 9, 22, 12, 37, 0, TimeSpan.Zero);

    /// <summary>
    /// Starts the fake Api and the site. With <paramref name="apiDown"/> the Api drops every connection without an
    /// answer, which the site sees as a network failure. (A closed port is not used: tests running in parallel could
    /// take it.)
    /// </summary>
    public static async Task<TestSite> StartAsync(bool apiDown = false, IDictionary<string, string?>? settings = null, DateTimeOffset? now = null)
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

        FixedClock clock = new(now ?? DefaultNow);
        WebApplication web = WebApp.Create([], all, out string? error, services => services.AddSingleton<TimeProvider>(clock))
            ?? throw new InvalidOperationException(error);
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

    private sealed record FakeCinema(string Slug, string Name, string City, string Address, double Latitude, double Longitude, string? Website, string? Chain, DateTimeOffset? ShowingsUpdatedAt, double? DistanceKm = null);

    private sealed record FakeFilm(int Id, string Slug, string Title, string? Description, string[] Genres, int DurationMinutes, string? Poster = null, string? Backdrop = null);

    private sealed record FakeShowing(int FilmId, string CinemaSlug, string Date, string[] Times, string? LanguageCode, string? Format, string? Room, string? Query = null);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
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

        FakeCinema castello = new("cinema-castello", "Cinema Castello", "Città di Castello", "Via 1", 43.46, 12.24, null, null, null);
        FakeCinema uci = new("uci-perugia", "UCI Cinemas Perugia", "Perugia", "Viale Centova, 1/D", 43.1, 12.36, "https://ucicinemas.it", "uci", new DateTimeOffset(2026, 9, 22, 1, 0, 0, TimeSpan.Zero));
        FakeFilm film = new(1, KnownFilm, "Nebbia sul Lago", "Una trama <inventata> per i test.", ["Giallo"], 100);
        FakeFilm other = new(2, "il-gatto-del-faro", "IL GATTO DEL FARO", null, [], 90);
        const string day = "2026-09-22";
        FakeShowing[] showings =
        [
            new(1, uci.Slug, day, ["14:10", "15:20", "21:00"], "ITA", "3D", "Sala 1"),
            new(1, castello.Slug, day, ["18:00"], "VO", null, null),
            new(2, uci.Slug, day, ["16:00"], "ITA", "2D", null),
        ];
        object[] calendar = [new { date = day, cinemas = new[] { castello.Slug, uci.Slug } }, new { date = "2026-09-24", cinemas = new[] { uci.Slug } }];

        // With lat and lon each cinema gets a rough distance (good enough for an order), the nearest first.
        api.MapGet("/api/v1/cinemas", (double? lat, double? lon) => lat is double la && lon is double lo
            ? [.. new[] { castello, uci }
                .Select(c => c with { DistanceKm = Math.Round(Math.Sqrt(Math.Pow(c.Latitude - la, 2) + Math.Pow(c.Longitude - lo, 2)) * 111, 1) })
                .OrderBy(c => c.DistanceKm)]
            : new[] { castello, uci });
        api.MapGet("/api/v1/films", (string? date) => date is null or day ? new[] { film, other } : []);
        api.MapGet("/api/v1/films/{slug}", (string slug) => slug == KnownFilm
            ? Results.Ok(film)
            : Results.Json(new { code = "film_not_found" }, statusCode: StatusCodes.Status404NotFound));
        // The query is echoed in every showing, so that a test can see what the site forwarded.
        api.MapGet("/api/v1/showings", (string? date, int? filmId, HttpRequest request) =>
            (date is null or day ? showings : []).Where(s => filmId is null || s.FilmId == filmId).Select(s => s with { Query = request.QueryString.Value }));
        api.MapGet("/api/v1/calendar", () => calendar);
        api.MapGet("/api/v1/admin/dataset-info", () => new { cinemas = 2, films = 1, showings = 0 });
        await api.StartAsync();
        return api;
    }
}
