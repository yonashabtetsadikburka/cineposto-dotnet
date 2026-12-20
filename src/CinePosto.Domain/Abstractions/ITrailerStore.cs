using CinePosto.Domain.Models;

namespace CinePosto.Domain.Abstractions;

/// <summary>
/// Keeps the trailer of each film with the moment a catalogue last confirmed it. A trailer is checked again on every
/// update, and one that is not confirmed for too long is thrown away.
/// </summary>
public interface ITrailerStore
{
    /// <summary>Deletes the trailers last confirmed before the given moment. Returns how many were deleted.</summary>
    Task<int> ExpireTrailersAsync(DateTimeOffset confirmedBefore, CancellationToken cancellationToken);

    /// <summary>The films that have showings and whose trailer was never checked, or last checked before the moment given.</summary>
    Task<IReadOnlyList<Film>> GetFilmsToCheckTrailerAsync(DateTimeOffset checkedBefore, CancellationToken cancellationToken);

    /// <summary>
    /// Stores what the catalogue answered: the id and language of a trailer, or <see langword="null"/> when it has none
    /// (then a trailer stored before is deleted), and the id of the film in the catalogue, or <see langword="null"/>
    /// when it found no film.
    /// </summary>
    Task SaveTrailerAsync(int filmId, string? key, string? language, int? tmdbId, DateTimeOffset checkedAt, CancellationToken cancellationToken);
}
