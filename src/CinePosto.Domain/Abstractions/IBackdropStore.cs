using CinePosto.Domain.Models;

namespace CinePosto.Domain.Abstractions;

/// <summary>
/// Keeps the results of backdrop lookups with the films, each with the moment it was made, so that a title is asked
/// once and an old result can be thrown away.
/// </summary>
public interface IBackdropStore
{
    /// <summary>Deletes the results of the lookups made before the given moment. Returns how many were deleted.</summary>
    Task<int> ExpireBackdropsAsync(DateTimeOffset madeBefore, CancellationToken cancellationToken);

    /// <summary>
    /// The films that have showings, no backdrop and no stored lookup result. A film whose backdrop came from a cinema
    /// is never in the list.
    /// </summary>
    Task<IReadOnlyList<Film>> GetFilmsNeedingBackdropAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Stores the result of a lookup: the address of a backdrop and of a poster, or <see langword="null"/> when the
    /// catalogue has none. A backdrop that came from a cinema is not replaced, and the poster of the catalogue is kept
    /// apart from the poster of the cinemas, which it never replaces (NFR-13). So is the title of the catalogue
    /// (<see cref="Text.TitleChoice"/>).
    /// </summary>
    Task SaveBackdropAsync(int filmId, string? backdropUrl, string? posterUrl, string? catalogueTitle, DateTimeOffset madeAt, CancellationToken cancellationToken);
}
