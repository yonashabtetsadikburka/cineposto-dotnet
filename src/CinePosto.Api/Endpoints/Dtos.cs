using System.Globalization;
using CinePosto.Domain.Models;
using CinePosto.Domain.Showings;

namespace CinePosto.Api.Endpoints;

/// <summary>Body of every error response. It carries a machine-readable code, never user-facing text.</summary>
internal sealed record ErrorBody(string Code);

internal sealed record CinemaDto(
    string Slug,
    string Name,
    string City,
    string Address,
    string Region,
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
            cinema.Latitude,
            cinema.Longitude,
            cinema.Website,
            cinema.Chain,
            cinema.ShowingsUpdatedAt,
            distanceKm is double km ? Math.Round(km, 1) : null);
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
    string? Poster,
    string? Backdrop,
    string? Description,
    string? Director,
    int? DurationMinutes,
    IReadOnlyList<string> Genres)
{
    public static FilmDto From(Film film) =>
        new(film.Id, film.Slug, film.Title, film.TitleNormalized, film.OriginalTitle, film.Poster, film.Backdrop, film.Description, film.Director, film.DurationMinutes, film.Genres);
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

internal sealed record DatasetInfoDto(int Cinemas, int Films, int Showings)
{
    public static DatasetInfoDto From(DatasetInfo info) => new(info.Cinemas, info.Films, info.Showings);
}
