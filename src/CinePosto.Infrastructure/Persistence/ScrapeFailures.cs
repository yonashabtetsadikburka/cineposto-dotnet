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

    private static string? Cut(string? text, int length) => text is not null && text.Length > length ? text[..length] : text;
}
