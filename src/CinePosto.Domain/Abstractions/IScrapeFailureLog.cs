using CinePosto.Domain.Models;

namespace CinePosto.Domain.Abstractions;

/// <summary>Keeps which cinema failed, when and why (FR-11).</summary>
public interface IScrapeFailureLog
{
    /// <summary>Records the failures of one pass of a run: 1 for the first pass, 2 for the second.</summary>
    Task RecordFailuresAsync(IReadOnlyList<ConnectorError> errors, int pass, CancellationToken cancellationToken);

    /// <summary>
    /// Records the final outcome of a cinema in a run: a failure without any film adds one to the runs in a row that
    /// failed for it, anything else resets them. Returns how many runs in a row failed.
    /// </summary>
    Task<int> RecordOutcomeAsync(string cinemaSlug, bool failed, CancellationToken cancellationToken);

    /// <summary>Deletes the failures recorded before <paramref name="recordedBefore"/>. Returns how many were deleted.</summary>
    Task<int> PruneFailuresAsync(DateTimeOffset recordedBefore, CancellationToken cancellationToken);
}
