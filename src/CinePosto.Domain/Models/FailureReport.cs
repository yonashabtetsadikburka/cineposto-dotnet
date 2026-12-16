namespace CinePosto.Domain.Models;

/// <summary>What the failure log says about the scraper (FR-11, FR-13).</summary>
public sealed record FailureReport
{
    /// <summary>
    /// A cinema is in <see cref="Alerts"/> when this many runs in a row failed for it without any film.
    /// </summary>
    public const int AlertThreshold = 3;

    /// <summary>The cinemas whose last <see cref="AlertThreshold"/> runs or more failed, the longest failing first.</summary>
    public required IReadOnlyList<CinemaFailureStreak> Alerts { get; init; }

    /// <summary>The failures recorded since the start of the report, the newest first.</summary>
    public required IReadOnlyList<ScrapeFailure> Recent { get; init; }
}

/// <summary>How many runs in a row failed for a cinema.</summary>
public sealed record CinemaFailureStreak(
    string CinemaSlug,
    string CinemaName,
    int ConsecutiveFailures,
    DateTimeOffset? LastFailureAt,
    DateTimeOffset? ShowingsUpdatedAt);

/// <summary>One failure of a cinema in a run of the scraper.</summary>
public sealed record ScrapeFailure(
    string CinemaSlug,
    DateTimeOffset OccurredAt,
    int Pass,
    string Phase,
    string ExceptionType,
    string? Url,
    string? Detail);
