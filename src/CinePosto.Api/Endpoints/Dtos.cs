using System.Globalization;
using CinePosto.Domain.Models;
using CinePosto.Domain.Cinemas;
using CinePosto.Domain.Showings;
using PlaceSlug = CinePosto.Domain.Text.Slug;

namespace CinePosto.Api.Endpoints;

/// <summary>Body of every error response. It carries a machine-readable code, never user-facing text.</summary>
internal sealed record ErrorBody(string Code);

internal sealed record CinemaDto(
    string Slug,
    string Name,
    string City,
    string Address,
    string Region,
    string? Province,
    string CitySlug,
    string RegionSlug,
    string? ProvinceSlug,
    double Latitude,
    double Longitude,
    string? Website,
    string? Chain,
    DateTimeOffset? ShowingsUpdatedAt,
    double? DistanceKm)
{
    /// <summary>The cinema, with its distance in kilometres from a point when one is given (rounded to 0.1 km).</summary>
    public static CinemaDto From(Cinema cinema, double? distanceKm = null) =>
        new(
            cinema.Slug,
            cinema.Name,
            cinema.City,
            cinema.Address,
            cinema.Region,
            cinema.Province,
            PlaceSlug.From(cinema.City),
            PlaceSlug.From(cinema.Region),
            string.IsNullOrEmpty(cinema.Province) ? null : PlaceSlug.From(cinema.Province),
            cinema.Latitude,
            cinema.Longitude,
            cinema.Website,
            cinema.Chain,
            cinema.ShowingsUpdatedAt,
            distanceKm is double km ? Math.Round(km, 1) : null);
}

/// <summary>A cinema found by a search, with its films of the day and its next start time (<c>HH:mm</c>).</summary>
internal sealed record CinemaMatchDto(CinemaDto Cinema, int FilmCount, string? NextTime);

/// <summary>How many cinemas a chain has: <c>uci</c>, <c>the-space</c> or <c>independent</c>.</summary>
internal sealed record ChainCountDto(string Chain, int Count);

/// <summary>
/// One page of a search of cinemas. <c>OutsideRadius</c> is how many more there are without the radius; <c>Chains</c>
/// counts the cinemas of the place before the filters.
/// </summary>
internal sealed record CinemaSearchDto(
    int Total,
    int OutsideRadius,
    int Page,
    int PageSize,
    IReadOnlyList<CinemaMatchDto> Items,
    IReadOnlyList<ChainCountDto> Chains)
{
    public static CinemaSearchDto From(CinemaSearchResult result, CinemaSearchQuery query) =>
        new(
            result.Total,
            result.OutsideRadius,
            query.Page,
            query.PageSize,
            [.. result.Items.Select(m => new CinemaMatchDto(
                CinemaDto.From(m.Cinema, m.DistanceKm),
                m.FilmCount,
                m.NextTime?.ToString(ShowingDto.TimeFormat, CultureInfo.InvariantCulture)))],
            [.. result.Chains.Select(c => new ChainCountDto(c.Chain, c.Count))]);
}

internal sealed record CalendarDayDto(string Date, IReadOnlyList<string> Cinemas)
{
    public static CalendarDayDto From(CalendarDay day) =>
        new(day.Date.ToString(ShowingDto.DateFormat, CultureInfo.InvariantCulture), day.CinemaSlugs);
}

internal sealed record FilmDto(
    int Id,
    string Slug,
    string Title,
    string TitleNormalized,
    string? OriginalTitle,
    string? PosterImage,
    string? BackdropImage,
    string? Description,
    string? Director,
    int? DurationMinutes,
    IReadOnlyList<string> Genres,
    string? TrailerKey,
    string? TrailerLanguage,
    string? CatalogueDescription)
{
    public static FilmDto From(Film film) =>
        new(film.Id, film.Slug, film.Title, film.TitleNormalized, film.OriginalTitle, film.PosterImage, film.BackdropImage, film.Description, film.Director, film.DurationMinutes, film.Genres, film.TrailerKey, film.TrailerLanguage, film.CatalogueDescription);
}

internal sealed record ShowingDto(
    int FilmId,
    string CinemaSlug,
    string Date,
    IReadOnlyList<string> Times,
    string? Screen,
    string? Language,
    string? SourceUrl,
    IReadOnlyList<string> SessionAttributes,
    string? LanguageCode,
    string? Format,
    string? Room)
{
    public const string DateFormat = "yyyy-MM-dd";
    public const string TimeFormat = "HH:mm";

    /// <summary>The showing as stored, plus its language (ITA or VO), format (2D or 3D) and room, read the same way for every source.</summary>
    public static ShowingDto From(Showing showing)
    {
        SessionInfo session = SessionInfo.From(showing.Language, showing.Screen, showing.SessionAttributes);
        return new(
            showing.FilmId,
            showing.CinemaSlug,
            showing.Date.ToString(DateFormat, CultureInfo.InvariantCulture),
            showing.Times.Select(t => t.ToString(TimeFormat, CultureInfo.InvariantCulture)).ToList(),
            showing.Screen,
            showing.Language,
            showing.SourceUrl,
            showing.SessionAttributes,
            session.Language,
            session.Format,
            session.Room);
    }
}

internal sealed record FailureReportDto(int AlertThreshold, IReadOnlyList<CinemaFailureStreak> Alerts, IReadOnlyList<ScrapeFailure> Recent)
{
    public static FailureReportDto From(FailureReport report) => new(FailureReport.AlertThreshold, report.Alerts, report.Recent);
}

internal sealed record DatasetInfoDto(int Cinemas, int Films, int Showings)
{
    public static DatasetInfoDto From(DatasetInfo info) => new(info.Cinemas, info.Films, info.Showings);
}
