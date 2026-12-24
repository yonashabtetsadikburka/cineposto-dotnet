using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Caching.Memory;

namespace CinePosto.Web.Catalog;

/// <summary>A cinema as the Api sends it. <see cref="DistanceKm"/> is set only when a point was given.</summary>
public sealed record CinemaInfo(
    string Slug,
    string Name,
    string City,
    string? Address = null,
    double Latitude = 0,
    double Longitude = 0,
    string? Website = null,
    string? Chain = null,
    DateTimeOffset? ShowingsUpdatedAt = null,
    double? DistanceKm = null,
    string? Region = null,
    string? Province = null,
    string? CitySlug = null,
    string? RegionSlug = null,
    string? ProvinceSlug = null)
{
    /// <summary>
    /// The website of a cinema whose showtimes are not collected: the only place where a visitor finds them. Null for
    /// the others, and when the website is not known.
    /// </summary>
    public string? ShowtimesElsewhere => ShowingsUpdatedAt is null ? Website : null;
}

/// <summary>A cinema found by a search, with its films of the day and its next start time.</summary>
public sealed record CinemaMatchInfo(CinemaInfo Cinema, int FilmCount, string? NextTime);

/// <summary>How many cinemas a chain has in the place that was searched, whatever the filters.</summary>
public sealed record ChainCountInfo(string Chain, int Count);

/// <summary>
/// One page of a search of cinemas: how many there are, how many more without the radius, the page and the count of each
/// chain.
/// </summary>
public sealed record CinemaSearchInfo(
    int Total,
    int OutsideRadius,
    IReadOnlyList<CinemaMatchInfo> Items,
    IReadOnlyList<ChainCountInfo>? Chains = null);

/// <summary>What <c>/api/v1/cinemas/search</c> is asked for. Null values are not sent.</summary>
public sealed record CinemaSearchRequest
{
    public GeoPoint? From { get; init; }

    public int? RadiusKm { get; init; }

    /// <summary>The rectangle to search in: west, south, east, north.</summary>
    public string? Bounds { get; init; }

    public string? Region { get; init; }

    public string? Province { get; init; }

    public string? City { get; init; }

    /// <summary>The chains to keep, as the Api names them; none keeps every cinema.</summary>
    public IReadOnlyList<string> Chains { get; init; } = [];

    public bool OpenOnly { get; init; }

    public required DateOnly Date { get; init; }

    public required TimeOnly After { get; init; }

    public required string Sort { get; init; }

    public int Page { get; init; } = 1;

    public required int PageSize { get; init; }

    /// <summary>The request as the query of the Api writes it.</summary>
    public string ToQuery()
    {
        List<(string Name, string? Value)> fields =
        [
            ("radius", RadiusKm?.ToString(CultureInfo.InvariantCulture)),
            ("bbox", Bounds),
            ("region", Region),
            ("province", Province),
            ("city", City),
            ("chain", Chains.Count == 0 ? null : string.Join(',', Chains)),
            ("open", OpenOnly ? "true" : null),
            ("date", Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("after", After.ToString("HH:mm", CultureInfo.InvariantCulture)),
            ("sort", Sort),
            ("page", Page.ToString(CultureInfo.InvariantCulture)),
            ("pageSize", PageSize.ToString(CultureInfo.InvariantCulture)),
        ];
        string text = string.Join('&', fields.Where(f => f.Value is not null).Select(f => $"{f.Name}={Uri.EscapeDataString(f.Value!)}"));
        return From is GeoPoint point ? $"{point.ToQuery()}&{text}" : text;
    }
}

/// <summary>
/// A film as the Api sends it. The Api gives the keys of its images (<see cref="PosterImage"/>,
/// <see cref="BackdropImage"/>); <see cref="Poster"/> and <see cref="Backdrop"/> are their addresses on the site
/// (<see cref="FilmImages"/>), set by <see cref="CatalogClient"/>.
/// </summary>
public sealed record FilmInfo(
    int Id,
    string Slug,
    string Title,
    string? Description = null,
    string? Poster = null,
    string? Backdrop = null,
    int? DurationMinutes = null,
    IReadOnlyList<string>? Genres = null,
    string? Director = null,
    string? OriginalTitle = null,
    string? TrailerKey = null,
    string? TrailerLanguage = null,
    string? PosterImage = null,
    string? BackdropImage = null,
    string? CatalogueDescription = null);

/// <summary>
/// A showing as the Api sends it: one film, one cinema, one day, its start times (<c>HH:mm</c>) and what they share
/// (language <c>ITA</c>/<c>VO</c>, format <c>2D</c>/<c>3D</c>, room). Missing values are null.
/// </summary>
public sealed record ShowingInfo(
    int FilmId,
    string CinemaSlug,
    string Date,
    IReadOnlyList<string> Times,
    string? LanguageCode = null,
    string? Format = null,
    string? Room = null,
    string? SourceUrl = null);

/// <summary>A day that has showings, and its cinemas.</summary>
public sealed record CalendarInfo(string Date, IReadOnlyList<string> Cinemas);

/// <summary>A point of the map, in decimal degrees.</summary>
public readonly record struct GeoPoint(double Latitude, double Longitude)
{
    /// <summary>The point as the query of the Api writes it.</summary>
    public string ToQuery() => string.Create(CultureInfo.InvariantCulture, $"lat={Latitude:0.######}&lon={Longitude:0.######}");
}

/// <summary>The Api did not answer, or answered with an error: the page cannot know what to show.</summary>
public sealed class CatalogUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Reads the catalog from the public Api. The web app has no other way to the data (AGENTS.md, section 2). Answers are
/// kept for <see cref="Lifetime"/>: the data changes once a day, and a page needs several of them.
/// </summary>
public sealed class CatalogClient(HttpClient http, IMemoryCache cache)
{
    /// <summary>How long an answer of the Api is kept.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    /// <summary>Every cinema. With a point, each has its distance and the list is ordered by it (the Api computes it).</summary>
    public async Task<IReadOnlyList<CinemaInfo>> GetCinemasAsync(CancellationToken cancellationToken, GeoPoint? from = null)
    {
        string path = from is GeoPoint point ? $"api/v1/cinemas?{point.ToQuery()}" : "api/v1/cinemas";
        List<CinemaInfo> cinemas = await GetCachedAsync<List<CinemaInfo>>(path, cancellationToken);
        return cinemas.Where(c => !string.IsNullOrEmpty(c.Slug) && !string.IsNullOrEmpty(c.Name)).ToList();
    }

    /// <summary>One page of the cinemas that match the request, ordered and measured by the Api.</summary>
    public async Task<CinemaSearchInfo> SearchCinemasAsync(CinemaSearchRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string path = $"api/v1/cinemas/search?{request.ToQuery()}";

        // Where visitors move the map is not kept: it would fill the cache with answers that nobody asks for again.
        return request.Bounds is null
            ? await GetCachedAsync<CinemaSearchInfo>(path, cancellationToken)
            : (await GetJsonAsync<CinemaSearchInfo>(path, cancellationToken))!;
    }

    /// <summary>The films that have showings on the day.</summary>
    public async Task<IReadOnlyList<FilmInfo>> GetFilmsAsync(DateOnly date, CancellationToken cancellationToken) =>
        [.. (await GetCachedAsync<List<FilmInfo>>($"api/v1/films?date={Iso(date)}", cancellationToken)).Select(OnSite)];

    /// <summary>Every film that has showings, on any day the Api has: what the search looks in.</summary>
    public async Task<IReadOnlyList<FilmInfo>> GetAllFilmsAsync(CancellationToken cancellationToken) =>
        [.. (await GetCachedAsync<List<FilmInfo>>("api/v1/films", cancellationToken)).Select(OnSite)];

    /// <summary>The showings of the day.</summary>
    public async Task<IReadOnlyList<ShowingInfo>> GetShowingsAsync(DateOnly date, CancellationToken cancellationToken) =>
        await GetCachedAsync<List<ShowingInfo>>($"api/v1/showings?date={Iso(date)}", cancellationToken);

    /// <summary>Every showing of a film, on every day the Api has.</summary>
    public async Task<IReadOnlyList<ShowingInfo>> GetFilmShowingsAsync(int filmId, CancellationToken cancellationToken) =>
        await GetCachedAsync<List<ShowingInfo>>(string.Create(CultureInfo.InvariantCulture, $"api/v1/showings?filmId={filmId}"), cancellationToken);

    /// <summary>The days that have showings, with their cinemas.</summary>
    public async Task<IReadOnlyList<CalendarInfo>> GetCalendarAsync(CancellationToken cancellationToken) =>
        await GetCachedAsync<List<CalendarInfo>>("api/v1/calendar", cancellationToken);

    /// <summary>The film with that slug, or <see langword="null"/> when the Api has none.</summary>
    public async Task<FilmInfo?> GetFilmAsync(string slug, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(slug);
        FilmInfo? film = await GetJsonAsync<FilmInfo>($"api/v1/films/{Uri.EscapeDataString(slug)}", cancellationToken, notFoundIsNull: true);
        return film is null ? null : OnSite(film);
    }

    // The images of a film are shown from the site, never from where they come from.
    private static FilmInfo OnSite(FilmInfo film) =>
        film with { Poster = FilmImages.PathOf(film.PosterImage), Backdrop = FilmImages.PathOf(film.BackdropImage) };

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task<T> GetCachedAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        string key = $"catalog:{path}";
        if (cache.TryGetValue(key, out T? cached) && cached is not null)
        {
            return cached;
        }

        T value = await GetJsonAsync<T>(path, cancellationToken)
            ?? throw new CatalogUnavailableException($"GET {path} answered with an empty body.");
        cache.Set(key, value, Lifetime);
        return value;
    }

    private async Task<T?> GetJsonAsync<T>(string path, CancellationToken cancellationToken, bool notFoundIsNull = false)
        where T : class
    {
        try
        {
            using HttpResponseMessage response = await http.GetAsync(path, cancellationToken);
            if (notFoundIsNull && response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new CatalogUnavailableException($"GET {path} answered {(int)response.StatusCode}.");
            }

            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new CatalogUnavailableException($"GET {path} answered with an empty body.");
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new CatalogUnavailableException($"GET {path} failed.", ex);
        }
    }
}
