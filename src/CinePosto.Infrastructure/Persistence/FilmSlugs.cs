using CinePosto.Domain.Text;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Persistence;

/// <summary>Gives each film a slug that no other film has. A slug, once given, is never changed.</summary>
internal static class FilmSlugs
{
    /// <summary>
    /// The slug of the title, or the first numbered copy (<c>-2</c>, <c>-3</c>, ...) that is free, among the stored
    /// films and those added to the context and not saved yet.
    /// </summary>
    public static async Task<string> NextFreeAsync(CinePostoDbContext db, string title, CancellationToken cancellationToken)
    {
        string root = Slug.From(title);
        for (int number = 1; ; number++)
        {
            string candidate = Slug.WithNumber(root, number);
            bool taken = db.Films.Local.Any(f => string.Equals(f.Slug, candidate, StringComparison.Ordinal))
                || await db.Films.AnyAsync(f => f.Slug == candidate, cancellationToken).ConfigureAwait(false);
            if (!taken)
            {
                return candidate;
            }
        }
    }

    /// <summary>
    /// Gives a slug to the films stored before slugs existed, oldest first, in one transaction. Returns how many were
    /// given. Does nothing, and opens no transaction, when every film has one.
    /// </summary>
    public static async Task<int> AssignMissingAsync(CinePostoDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Films.AnyAsync(f => f.Slug == null, cancellationToken).ConfigureAwait(false))
        {
            return 0;
        }

        // The transaction takes the write lock first, so that the Api and the scraper starting together cannot both
        // give the same slug.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        List<FilmEntity> missing = await db.Films.Where(f => f.Slug == null).OrderBy(f => f.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (FilmEntity film in missing)
        {
            film.Slug = await NextFreeAsync(db, film.Title, cancellationToken).ConfigureAwait(false);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return missing.Count;
    }
}
