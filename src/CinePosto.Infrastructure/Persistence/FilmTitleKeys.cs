using CinePosto.Domain.Text;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Persistence;

/// <summary>
/// Corrects the films stored when the number at the end of a title was dropped: "Toy Story 4" had the key of "Toy Story",
/// so the next film of that name would have taken its row, and its address with it.
/// </summary>
internal static class FilmTitleKeys
{
    /// <summary>
    /// Gives their own key to the stored films whose title ends with a number. Returns how many were corrected. Opens no
    /// transaction when there is nothing to do.
    /// </summary>
    public static async Task<int> CorrectNumberedAsync(CinePostoDbContext db, CancellationToken cancellationToken)
    {
        if ((await ReadOutdatedAsync(db, cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            return 0;
        }

        // The Api and the scraper can start together: the transaction takes the write lock, then the rows are read again.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        List<int> outdated = await ReadOutdatedAsync(db, cancellationToken).ConfigureAwait(false);
        foreach (FilmEntity film in await db.Films.Where(f => outdated.Contains(f.Id)).ToListAsync(cancellationToken).ConfigureAwait(false))
        {
            film.TitleNormalized = TitleNormalizer.Normalize(film.Title);
            film.TitleKey = TitleNormalizer.Key(film.TitleNormalized);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return outdated.Count;
    }

    // A key that another film already has is left alone: the film with that key is the one the next scrape will use.
    private static async Task<List<int>> ReadOutdatedAsync(CinePostoDbContext db, CancellationToken cancellationToken)
    {
        var films = await db.Films.AsNoTracking().OrderBy(f => f.Id).Select(f => new { f.Id, f.Title, f.TitleKey })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        HashSet<string> keys = [.. films.Select(f => f.TitleKey)];
        return
        [
            .. films.Select(f => (f.Id, f.TitleKey, Key: TitleNormalizer.Key(TitleNormalizer.Normalize(f.Title))))
                .Where(f => f.Key.Length > 0 && char.IsAsciiDigit(f.Key[^1]) && f.Key != f.TitleKey && keys.Add(f.Key))
                .Select(f => f.Id),
        ];
    }
}
