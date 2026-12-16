using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Persistence;

/// <summary>Creates the database when missing and applies pending migrations.</summary>
public static class DatabaseInitializer
{
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;

    /// <summary>
    /// Applies pending migrations and switches the file to write-ahead logging, so the Api can read while the
    /// scraper writes. Then gives a slug to the films stored before slugs existed,
    /// corrects the keys of the films whose title ends with a number, and makes one film of the films stored twice
    /// because of accents or a language version in the title. Retries when another process holds the database lock.
    /// </summary>
    public static async Task MigrateAsync(CinePostoDbContext context, CancellationToken cancellationToken, int maxAttempts = 5)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
                await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
                await FilmSlugs.AssignMissingAsync(context, cancellationToken).ConfigureAwait(false);
                await FilmTitleKeys.CorrectNumberedAsync(context, cancellationToken).ConfigureAwait(false);
                await FilmTitleKeys.MergeDuplicatesAsync(context, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is SqliteBusy or SqliteLocked && attempt < maxAttempts)
            {
                // What changed in the failed attempt was not saved: the next attempt starts again from the database.
                context.ChangeTracker.Clear();
                await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
