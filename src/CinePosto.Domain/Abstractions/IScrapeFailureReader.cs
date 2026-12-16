using CinePosto.Domain.Models;

namespace CinePosto.Domain.Abstractions;

/// <summary>Reads the failure log of the scraper.</summary>
public interface IScrapeFailureReader
{
    /// <summary>
    /// The cinemas that failed <see cref="FailureReport.AlertThreshold"/> runs in a row or more, and at most
    /// <paramref name="limit"/> failures recorded since <paramref name="since"/>.
    /// </summary>
    Task<FailureReport> GetFailureReportAsync(DateTimeOffset since, int limit, CancellationToken cancellationToken);
}
