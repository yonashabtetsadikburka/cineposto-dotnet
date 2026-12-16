using CinePosto.Domain.Models;

namespace CinePosto.Domain.Abstractions;

/// <summary>Finds the trailer of a film in an external catalogue: the id of a YouTube video.</summary>
public interface ITrailerProvider
{
    /// <summary>
    /// Looks a film up by title. A failure of the catalogue is reported in the result, not thrown; only cancelling the
    /// token throws.
    /// </summary>
    Task<TrailerLookup> FindAsync(string title, CancellationToken cancellationToken);
}
