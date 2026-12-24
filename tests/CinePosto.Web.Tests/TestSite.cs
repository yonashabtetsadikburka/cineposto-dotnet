using System.Globalization;
using System.Net;
using CinePosto.Domain.Cinemas;
using CinePosto.Domain.Geo;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;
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
    /// <summary>The YouTube video id of the trailer of "Nebbia sul Lago".</summary>
    public const string KnownTrailer = "dQw4w9WgXcQ";

    /// <summary>The key of the poster of "Nebbia sul Lago", which the fake Api serves as <see cref="KnownImageBytes"/>.</summary>
    public const string KnownImage = "4f2a0c1e9b7d3a5f6e8c0b2d4a6f8e0c1b3d5f7a9c2e4b6d8f0a1c3e5b7d9f1a";

    /// <summary>A PNG of one pixel: the bytes of <see cref="KnownImage"/>.</summary>
    public static readonly byte[] KnownImageBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    public static readonly DateTimeOffset DefaultNow = new(2026, 9, 22, 12, 37, 0, TimeSpan.Zero);

    /// <summary>
    /// Starts the fake Api and the site. With <paramref name="apiDown"/> the Api drops every connection without an
    /// answer, which the site sees as a network failure. (A closed port is not used: tests running in parallel could
    /// take it.) With <paramref name="listedOnly"/> there is a third cinema, whose showtimes are not collected. "Nebbia sul
    /// Lago" has the trailer <see cref="KnownTrailer"/> in Italian, or <paramref name="trailerKey"/> when one is given
    /// ("" for none). With <paramref name="manyCinemas"/> the search finds a large catalogue: 60 copies of a cinema, on
    /// three pages of the list, or 250 for the map.
    /// </summary>
    public static async Task<TestSite> StartAsync(bool apiDown = false, bool listedOnly = false, IDictionary<string, string?>? settings = null, DateTimeOffset? now = null, string? trailerKey = null, bool manyCinemas = false)
    {
        WebApplication api = await StartFakeApiAsync(apiDown, listedOnly, trailerKey ?? KnownTrailer, manyCinemas);
        string apiUrl = AddressOf(api);

        Dictionary<string, string?> all = new()
        {
            ["CINEPOSTO_API_BASE_URL"] = apiUrl,
            ["WEB_ROOT"] = WebRoot(),
            ["urls"] = "http://127.0.0.1:0",
            // The tests ask many pages from one address: the limits are tested on their own (RequestLimitsTests).
            ["CINEPOSTO_PAGE_REQUESTS_PER_MINUTE"] = "1000000",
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

    private sealed record FakeCinema(string Slug, string Name, string City, string Address, double Latitude, double Longitude, string? Website, string? Chain, DateTimeOffset? ShowingsUpdatedAt, double? DistanceKm = null)
    {
        public string Region => "Umbria";

        public string Province => "Perugia";

        public string RegionSlug => "umbria";

        public string ProvinceSlug => "perugia";

        public string CitySlug => Domain.Text.Slug.From(City);
    }

    private sealed record FakeFilm(int Id, string Slug, string Title, string? Description, string[] Genres, int DurationMinutes, string? PosterImage = null, string? BackdropImage = null, string? TrailerKey = null, string? TrailerLanguage = null, string? CatalogueDescription = null);

    private sealed record FakeShowing(int FilmId, string CinemaSlug, string Date, string[] Times, string? LanguageCode, string? Format, string? Room, string? Query = null, string? SourceUrl = null);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    // The search of the Api, with its real rules on the cinemas of this class (and copies of them, when asked for many).
    private static object SearchCinemas(IQueryCollection query, FakeCinema[] cinemas, FakeShowing[] showings, bool many)
    {
        string? Value(string name) => query[name].FirstOrDefault();
        double? Number(string name) => Value(name) is string text ? double.Parse(text, CultureInfo.InvariantCulture) : null;

        CinemaSearchQuery search = new()
        {
            From = Number("lat") is double lat && Number("lon") is double lon ? (lat, lon) : null,
            RadiusKm = Number("radius"),
            Bounds = Value("bbox") is string box && box.Split(',').Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray() is [var west, var south, var east, var north]
                ? new GeoBounds(west, south, east, north)
                : null,
            Region = Value("region"),
            Province = Value("province"),
            City = Value("city"),
            Chains = Value("chain")?.Split(',') ?? [],
            WithShowingsOnly = Value("open") == "true",
            Sort = Value("sort") switch { "name" => CinemaSort.Name, "films" => CinemaSort.Films, _ => CinemaSort.Default },
            Page = int.Parse(Value("page")!, CultureInfo.InvariantCulture),
            PageSize = int.Parse(Value("pageSize")!, CultureInfo.InvariantCulture),
        };
        List<CinemaDayProgramme> programmes = [.. showings
            .Where(s => s.Date == Value("date"))
            .GroupBy(s => s.CinemaSlug)
            .Select(g => new CinemaDayProgramme(
                g.Key,
                g.Select(s => s.FilmId).Distinct().Count(),
                [.. g.SelectMany(s => s.Times).Select(t => TimeOnly.ParseExact(t, "HH:mm", CultureInfo.InvariantCulture))]))];
        List<Cinema> domain = [.. cinemas.Select(c => new Cinema
        {
            Slug = c.Slug,
            Name = c.Name,
            City = c.City,
            Address = c.Address,
            Province = c.Province,
            Latitude = c.Latitude,
            Longitude = c.Longitude,
            Chain = c.Chain,
            Website = c.Website,
            ShowingsUpdatedAt = c.ShowingsUpdatedAt,
        })];

        if (many)
        {
            domain = [.. Enumerable.Range(1, search.PageSize > 100 ? 250 : 60).Select(i => domain[0] with { Slug = $"copia-{i:00}", Name = $"Copia {i:00}" })];
        }

        CinemaSearchResult result = CinemaSearch.Run(domain, programmes, search, TimeOnly.ParseExact(Value("after")!, "HH:mm", CultureInfo.InvariantCulture));
        return new
        {
            result.Total,
            result.OutsideRadius,
            search.Page,
            search.PageSize,
            items = result.Items.Select(m => new
            {
                cinema = new
                {
                    m.Cinema.Slug,
                    m.Cinema.Name,
                    m.Cinema.City,
                    m.Cinema.Address,
                    m.Cinema.Latitude,
                    m.Cinema.Longitude,
                    m.Cinema.Chain,
                    m.Cinema.Website,
                    m.Cinema.ShowingsUpdatedAt,
                    DistanceKm = m.DistanceKm is double km ? Math.Round(km, 1) : (double?)null,
                },
                m.FilmCount,
                NextTime = m.NextTime?.ToString("HH:mm", CultureInfo.InvariantCulture),
            }),
            result.Chains,
        };
    }

    private static string AddressOf(WebApplication app) =>
        app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

    // The Api as the site sees it: camelCase JSON, a code in every error body.
    private static async Task<WebApplication> StartFakeApiAsync(bool dropEveryConnection, bool listedOnly, string trailerKey, bool manyCinemas)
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
        FakeCinema listed = new("the-space-corciano", "The Space Cinema Corciano", "Corciano", "Via 2", 43.09, 12.31, "https://www.thespacecinema.it", "the-space", null);
        FakeCinema[] cinemas = listedOnly ? [castello, listed, uci] : [castello, uci];
        FakeFilm film = new(1, KnownFilm, "Nebbia sul Lago", "Una trama <inventata> per i test.", ["Giallo"], 100, PosterImage: KnownImage)
        {
            TrailerKey = trailerKey.Length == 0 ? null : trailerKey,
            TrailerLanguage = trailerKey.Length == 0 ? null : "it",
            CatalogueDescription = "La trama del catalogo, che non si vede.",
        };
        FakeFilm other = new(2, "il-gatto-del-faro", "IL GATTO DEL FARO", null, [], 90, CatalogueDescription: "La trama <del catalogo> per i test.");
        const string day = "2026-09-22";
        FakeShowing[] showings =
        [
            new(1, uci.Slug, day, ["14:10", "15:20", "21:00"], "ITA", "3D", "Sala 1"),
            new(1, castello.Slug, day, ["18:00"], "VO", null, null, SourceUrl: "https://cinemacastello.example/biglietti"),
            new(2, uci.Slug, day, ["16:00"], "ITA", "2D", null, SourceUrl: "https://ucicinemas.it/film/il-gatto-del-faro"),
        ];
        object[] calendar = [new { date = day, cinemas = new[] { castello.Slug, uci.Slug } }, new { date = "2026-09-24", cinemas = new[] { uci.Slug } }];

        // With lat and lon each cinema gets a rough distance (good enough for an order), the nearest first.
        api.MapGet("/api/v1/cinemas", (double? lat, double? lon) => lat is double la && lon is double lo
            ? [.. cinemas
                .Select(c => c with { DistanceKm = Math.Round(Math.Sqrt(Math.Pow(c.Latitude - la, 2) + Math.Pow(c.Longitude - lo, 2)) * 111, 1) })
                .OrderBy(c => c.DistanceKm)]
            : cinemas);
        api.MapGet("/api/v1/cinemas/search", (HttpRequest request) => SearchCinemas(request.Query, cinemas, showings, manyCinemas));
        api.MapGet("/api/v1/films", (string? date) => date is null or day ? new[] { film, other } : []);
        api.MapGet("/api/v1/films/{slug}", (string slug) => new[] { film, other }.FirstOrDefault(f => f.Slug == slug) is FakeFilm found
            ? Results.Ok(found)
            : Results.Json(new { code = "film_not_found" }, statusCode: StatusCodes.Status404NotFound));
        // The query is echoed in every showing, so that a test can see what the site forwarded.
        api.MapGet("/api/v1/showings", (string? date, int? filmId, HttpRequest request) =>
            (date is null or day ? showings : []).Where(s => filmId is null || s.FilmId == filmId).Select(s => s with { Query = request.QueryString.Value }));
        api.MapGet("/api/v1/calendar", () => calendar);
        api.MapGet("/api/v1/images/{key}", (string key) => key == KnownImage
            ? Results.File(KnownImageBytes, "image/png")
            : Results.NotFound());
        api.MapGet("/api/v1/admin/dataset-info", () => new { cinemas = 2, films = 1, showings = 0 });
        await api.StartAsync();
        return api;
    }
}
