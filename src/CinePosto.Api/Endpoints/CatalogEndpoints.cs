using System.Globalization;
using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Cinemas;
using CinePosto.Domain.Geo;
using CinePosto.Domain.Images;
using CinePosto.Domain.Models;

namespace CinePosto.Api.Endpoints;

/// <summary>Read-only catalog endpoints and the token-protected admin endpoint.</summary>
internal static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder api = app.MapGroup("/api/v1");
        api.MapGet("/cinemas", GetCinemasAsync);
        api.MapGet("/cinemas/search", SearchCinemasAsync);
        api.MapGet("/films", GetFilmsAsync);
        api.MapGet("/films/{slug}", GetFilmAsync);
        api.MapGet("/showings", GetShowingsAsync);
        api.MapGet("/calendar", GetCalendarAsync);
        api.MapGet("/images/{key}", GetImageAsync);
        api.MapGet("/admin/dataset-info", GetDatasetInfoAsync);
        api.MapGet("/admin/failures", GetFailuresAsync);
        return app;
    }

    /// <summary>
    /// Every cinema, ordered by name. With <c>lat</c> and <c>lon</c> (decimal degrees, both or neither) each cinema has its
    /// distance from that point and the list is ordered by distance, then by name. 400 <c>invalid_position</c> otherwise.
    /// </summary>
    internal static async Task<IResult> GetCinemasAsync(IShowtimeReader reader, string? lat, string? lon, CancellationToken cancellationToken)
    {
        if (!TryParsePosition(lat, lon, out (double Latitude, double Longitude)? from))
        {
            return Results.Json(new ErrorBody("invalid_position"), statusCode: StatusCodes.Status400BadRequest);
        }

        IReadOnlyList<Cinema> cinemas = await reader.GetCinemasAsync(cancellationToken);
        if (from is not (double latitude, double longitude))
        {
            return Results.Ok(cinemas.Select(c => CinemaDto.From(c)));
        }

        return Results.Ok(cinemas
            .Select(c => CinemaDto.From(c, GeoDistance.Kilometres(latitude, longitude, c.Latitude, c.Longitude)))
            .OrderBy(c => c.DistanceKm)
            .ThenBy(c => c.Name, StringComparer.Ordinal));
    }

    /// <summary>
    /// The cinemas that match every condition of the query, one page at a time (<see cref="CinemaSearchParameters"/>).
    /// 400 with a code when a value cannot be read.
    /// </summary>
    internal static async Task<IResult> SearchCinemasAsync(
        IShowtimeReader reader,
        [AsParameters] CinemaSearchParameters parameters,
        CancellationToken cancellationToken)
    {
        if (!parameters.TryRead(out CinemaSearchQuery query, out DateOnly? date, out TimeOnly? after, out string? error))
        {
            return Results.Json(new ErrorBody(error), statusCode: StatusCodes.Status400BadRequest);
        }

        IReadOnlyList<Cinema> cinemas = await reader.GetCinemasAsync(cancellationToken);
        IReadOnlyList<CinemaDayProgramme> programmes = date is DateOnly day ? await reader.GetDayProgrammesAsync(day, cancellationToken) : [];
        return Results.Ok(CinemaSearchDto.From(CinemaSearch.Run(cinemas, programmes, query, after), query));
    }

    /// <summary>
    /// A kept image of a film, by the key that the films give (<c>posterImage</c>, <c>backdropImage</c>): the address of
    /// the image is never given, so a page shows only images of CinePosto. The key is the hash of the bytes, so the
    /// answer never changes and may be kept. 404 for any other key.
    /// </summary>
    internal static async Task<IResult> GetImageAsync(IImageReader images, HttpContext context, string key, CancellationToken cancellationToken)
    {
        if (await images.GetImageAsync(key, cancellationToken) is not StoredImage image)
        {
            return Results.NotFound();
        }

        context.Response.Headers.CacheControl = ImageCacheControl;
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(image.Bytes, image.ContentType);
    }

    /// <summary>How long an image may be kept by whoever asks: a week, and it never changes.</summary>
    internal const string ImageCacheControl = "public, max-age=604800, immutable";

    /// <summary>The days that have showings, and the cinemas of each day.</summary>
    internal static async Task<IResult> GetCalendarAsync(IShowtimeReader reader, CancellationToken cancellationToken)
    {
        IReadOnlyList<CalendarDay> days = await reader.GetCalendarAsync(cancellationToken);
        return Results.Ok(days.Select(CalendarDayDto.From));
    }

    internal static async Task<IResult> GetFilmsAsync(IShowtimeReader reader, string? date, CancellationToken cancellationToken)
    {
        if (!TryParseDate(date, out DateOnly? day))
        {
            return InvalidDate();
        }

        IReadOnlyList<Film> films = await reader.GetFilmsAsync(day, cancellationToken);
        return Results.Ok(films.Select(FilmDto.From));
    }

    /// <summary>One film by its slug, also when it has no showings left. 404 with the code <c>film_not_found</c> otherwise.</summary>
    internal static async Task<IResult> GetFilmAsync(IShowtimeReader reader, string slug, CancellationToken cancellationToken)
    {
        Film? film = await reader.GetFilmBySlugAsync(slug, cancellationToken);
        return film is null
            ? Results.Json(new ErrorBody("film_not_found"), statusCode: StatusCodes.Status404NotFound)
            : Results.Ok(FilmDto.From(film));
    }

    internal static async Task<IResult> GetShowingsAsync(
        IShowtimeReader reader,
        string? date,
        string? cinema,
        int? filmId,
        CancellationToken cancellationToken)
    {
        if (!TryParseDate(date, out DateOnly? day))
        {
            return InvalidDate();
        }

        IReadOnlyList<Showing> showings = await reader.GetShowingsAsync(day, cinema, filmId, cancellationToken);
        return Results.Ok(showings.Select(ShowingDto.From));
    }

    /// <summary>The most failures listed by <see cref="GetFailuresAsync"/>.</summary>
    internal const int MaxFailures = 200;

    /// <summary>
    /// The failure log of the scraper: the cinemas that failed <see cref="FailureReport.AlertThreshold"/> runs in a row or
    /// more (FR-13), and the failures of the last <c>days</c> days, 7 by default, from 1 to 90 (FR-11), at most
    /// <see cref="MaxFailures"/>. 401 without the admin token, 400 <c>invalid_days</c>.
    /// </summary>
    internal static async Task<IResult> GetFailuresAsync(
        IScrapeFailureReader reader,
        AdminOptions admin,
        TimeProvider clock,
        HttpRequest request,
        string? days,
        CancellationToken cancellationToken)
    {
        if (!admin.Matches(request.Headers[AdminOptions.HeaderName].FirstOrDefault()))
        {
            return Results.Json(new ErrorBody("unauthorized"), statusCode: StatusCodes.Status401Unauthorized);
        }

        int dayCount = 7;
        if (days is not null && (!int.TryParse(days, NumberStyles.None, CultureInfo.InvariantCulture, out dayCount) || dayCount is < 1 or > 90))
        {
            return Results.Json(new ErrorBody("invalid_days"), statusCode: StatusCodes.Status400BadRequest);
        }

        FailureReport report = await reader.GetFailureReportAsync(clock.GetUtcNow().AddDays(-dayCount), MaxFailures, cancellationToken);
        return Results.Ok(FailureReportDto.From(report));
    }

    internal static async Task<IResult> GetDatasetInfoAsync(
        IShowtimeReader reader,
        AdminOptions admin,
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (!admin.Matches(request.Headers[AdminOptions.HeaderName].FirstOrDefault()))
        {
            return Results.Json(new ErrorBody("unauthorized"), statusCode: StatusCodes.Status401Unauthorized);
        }

        DatasetInfo info = await reader.GetDatasetInfoAsync(cancellationToken);
        return Results.Ok(DatasetInfoDto.From(info));
    }

    /// <summary>Parses an optional <c>yyyy-MM-dd</c> date. A missing value is valid and yields <see langword="null"/>.</summary>
    internal static bool TryParseDate(string? value, out DateOnly? date)
    {
        date = null;
        if (string.IsNullOrEmpty(value))
        {
            return true;
        }

        if (DateOnly.TryParseExact(value, ShowingDto.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsed))
        {
            date = parsed;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Parses an optional position given as two invariant decimal numbers. Neither is valid and yields
    /// <see langword="null"/>; only one of them, a text that is not a number, or a point off the Earth is not valid.
    /// </summary>
    internal static bool TryParsePosition(string? lat, string? lon, out (double Latitude, double Longitude)? position)
    {
        position = null;
        if (string.IsNullOrEmpty(lat) && string.IsNullOrEmpty(lon))
        {
            return true;
        }

        const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (double.TryParse(lat, style, CultureInfo.InvariantCulture, out double latitude)
            && double.TryParse(lon, style, CultureInfo.InvariantCulture, out double longitude)
            && GeoDistance.IsValid(latitude, longitude))
        {
            position = (latitude, longitude);
            return true;
        }

        return false;
    }

    private static IResult InvalidDate() => Results.Json(new ErrorBody("invalid_date"), statusCode: StatusCodes.Status400BadRequest);
}
