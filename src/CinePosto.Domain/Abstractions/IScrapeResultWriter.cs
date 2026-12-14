using CinePosto.Domain.Models;

namespace CinePosto.Domain.Abstractions;

/// <summary>Stores the outcome of scraping a cinema.</summary>
public interface IScrapeResultWriter
{
    /// <summary>
    /// Stores the cinema and the films and showings of a scrape result. Storing the same result twice
    /// leaves the catalog unchanged. A result with errors and no films keeps the showings already stored.
    /// </summary>
    Task<SaveOutcome> SaveAsync(Cinema cinema, ScrapeResult result, CancellationToken cancellationToken);

    /// <summary>
    /// Stores the cinemas, so that they are listed also when nothing was scraped for them. Stored showings stay, except
    /// those of the cinemas in <paramref name="withoutShowtimes"/>, which are deleted. Returns how many were deleted.
    /// </summary>
    Task<int> ListCinemasAsync(IReadOnlyList<Cinema> cinemas, IReadOnlySet<string> withoutShowtimes, CancellationToken cancellationToken);
}
