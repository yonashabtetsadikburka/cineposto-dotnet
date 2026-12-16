using CinePosto.Domain.Models;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Persistence;

/// <summary>The failure log of the scraper (FR-11): which cinema failed, when and why.</summary>
internal static class ScrapeFailures
{
    /// <summary>Longest detail kept: a longer one is cut.</summary>
    public const int MaxDetailLength = 1000;

    private const int MaxUrlLength = 2000;

    public static async Task RecordAsync(CinePostoDbContext db, IReadOnlyList<ConnectorError> errors, int pass, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentOutOfRangeException.ThrowIfLessThan(pass, 1);

        db.ScrapeFailures.AddRange(errors.Select(e => new ScrapeFailureEntity
        {
            CinemaSlug = e.CinemaSlug,
            OccurredAtUtc = e.Timestamp.UtcDateTime,
            Pass = pass,
            Phase = e.Phase,
            ExceptionType = e.ExceptionType,
            Url = Cut(e.Url, MaxUrlLength),
            Detail = Cut(e.Detail, MaxDetailLength),
        }));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public static Task<int> PruneAsync(CinePostoDbContext db, DateTimeOffset recordedBefore, CancellationToken cancellationToken)
    {
        DateTime limit = recordedBefore.UtcDateTime;
        return db.ScrapeFailures.Where(f => f.OccurredAtUtc < limit).ExecuteDeleteAsync(cancellationToken);
    }

    public static async Task<int> RecordOutcomeAsync(
        CinePostoDbContext db, string cinemaSlug, bool failed, DateTimeOffset at, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cinemaSlug);

        CinemaEntity cinema = await db.Cinemas.SingleOrDefaultAsync(c => c.Slug == cinemaSlug, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Cinema '{cinemaSlug}' is not stored.");
        if (failed)
        {
            cinema.ConsecutiveFailures++;
            cinema.LastFailureAtUtc = at.UtcDateTime;
        }
        else
        {
            cinema.ConsecutiveFailures = 0;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return cinema.ConsecutiveFailures;
    }

    public static async Task<FailureReport> ReportAsync(CinePostoDbContext db, DateTimeOffset since, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);

        List<CinemaEntity> failing = await db.Cinemas.AsNoTracking()
            .Where(c => c.ConsecutiveFailures >= FailureReport.AlertThreshold)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        DateTime limitDate = since.UtcDateTime;
        List<ScrapeFailureEntity> recent = await db.ScrapeFailures.AsNoTracking()
            .Where(f => f.OccurredAtUtc >= limitDate)
            .OrderByDescending(f => f.OccurredAtUtc)
            .ThenByDescending(f => f.Id)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new FailureReport
        {
            Alerts = [.. failing
                .OrderByDescending(c => c.ConsecutiveFailures)
                .ThenBy(c => c.Slug, StringComparer.Ordinal)
                .Select(c => new CinemaFailureStreak(c.Slug, c.Name, c.ConsecutiveFailures, Utc(c.LastFailureAtUtc), Utc(c.ShowingsUpdatedAtUtc)))],
            Recent = [.. recent.Select(f => new ScrapeFailure(
                f.CinemaSlug, Utc(f.OccurredAtUtc)!.Value, f.Pass, f.Phase, f.ExceptionType, f.Url, f.Detail))],
        };
    }

    private static DateTimeOffset? Utc(DateTime? value) =>
        value is DateTime time ? new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc)) : null;

    private static string? Cut(string? text, int length) => text is not null && text.Length > length ? text[..length] : text;
}
