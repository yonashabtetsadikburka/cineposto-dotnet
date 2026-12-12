using CinePosto.Domain.Models;

namespace CinePosto.Domain.Abstractions;

/// <summary>Reads the stored catalog of cinemas, films and showings.</summary>
public interface IShowtimeReader
{
    /// <summary>Returns all stored cinemas ordered by name.</summary>
    Task<IReadOnlyList<Cinema>> GetCinemasAsync(CancellationToken cancellationToken);

    /// <summary>Returns the films that have showings, optionally only on the given day, ordered by title.</summary>
    Task<IReadOnlyList<Film>> GetFilmsAsync(DateOnly? date, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the film with the given slug, also when it has no showings left, or <see langword="null"/> when no film
    /// has it. The comparison is exact: slugs are lowercase.
    /// </summary>
    Task<Film?> GetFilmBySlugAsync(string slug, CancellationToken cancellationToken);

    /// <summary>Returns the showings matching every filter that is set, ordered by date and cinema.</summary>
    Task<IReadOnlyList<Showing>> GetShowingsAsync(DateOnly? date, string? cinemaSlug, int? filmId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the days that have showings with at least one start time, in date order, each with its cinemas ordered by
    /// slug. Lets a page find "the next day with something" without reading every showing.
    /// </summary>
    Task<IReadOnlyList<CalendarDay>> GetCalendarAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Returns, for each cinema with at least one start time on the day, how many films it shows and its start times.
    /// </summary>
    Task<IReadOnlyList<CinemaDayProgramme>> GetDayProgrammesAsync(DateOnly date, CancellationToken cancellationToken);

    /// <summary>Returns the row counts of the stored catalog.</summary>
    Task<DatasetInfo> GetDatasetInfoAsync(CancellationToken cancellationToken);
}
