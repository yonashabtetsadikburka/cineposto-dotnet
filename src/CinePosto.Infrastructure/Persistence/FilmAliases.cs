namespace CinePosto.Infrastructure.Persistence;

/// <summary>The keys of the other titles of a film (<see cref="FilmAliasEntity"/>).</summary>
internal static class FilmAliases
{
    /// <summary>
    /// Makes the key find the film, in place of the film it found before. The change is saved with the next save of the
    /// context. A key that starts with <c>#</c> is the place-holder of a merge, never a title, and is not kept.
    /// </summary>
    public static async Task RememberAsync(CinePostoDbContext db, string titleKey, FilmEntity film, CancellationToken cancellationToken)
    {
        if (titleKey.Length == 0 || titleKey.StartsWith('#'))
        {
            return;
        }

        FilmAliasEntity? alias = await db.FilmAliases.FindAsync([titleKey], cancellationToken).ConfigureAwait(false);
        if (alias is null)
        {
            db.FilmAliases.Add(new FilmAliasEntity { TitleKey = titleKey, Film = film });
        }
        else
        {
            alias.Film = film;
        }
    }
}
