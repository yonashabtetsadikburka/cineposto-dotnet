using System.Globalization;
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

    /// <summary>
    /// Gives each stored film the key of its normalized title, and makes one film of the films that are one
    /// (<see cref="TitleMatcher.AreSameFilm"/>): "Succederà questa notte", "Succedera Questa Notte" and "Succederà questa
    /// notte - VOS" were three films before the key left out accents and language versions, and "I swear" and "I SWEAR – È
    /// PIÙ FORTE DI ME" two. Films with one id in the catalogue are one too when their titles have the same first part
    /// (<see cref="TitleMatcher.AreSameCatalogueFilm"/>): "I swear" from a cinema that gives no duration. The film stored
    /// first stays, with its address; it takes the showings of the others, the details it lacks and the better written
    /// title, and the key of that title. The keys the films had before stay as aliases of the film kept
    /// (<see cref="FilmAliasEntity"/>), so that the next scrape finds it. The version in the title of a film goes to its
    /// showings that have no language. Returns how many films were removed. Opens no transaction when there is nothing
    /// to do.
    /// </summary>
    public static async Task<int> MergeDuplicatesAsync(CinePostoDbContext db, CancellationToken cancellationToken)
    {
        if (Outdated(await db.Films.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            return 0;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        List<List<FilmEntity>> outdated = Outdated(await db.Films.ToListAsync(cancellationToken).ConfigureAwait(false));
        if (outdated.Count == 0)
        {
            return 0;
        }

        // The keys are unique: they are freed first, so that no film takes the key of another before it changes.
        Dictionary<FilmEntity, string> keysBefore = outdated.SelectMany(g => g).ToDictionary(f => f, f => f.TitleKey);
        foreach (FilmEntity film in outdated.SelectMany(g => g))
        {
            film.TitleKey = "#" + film.Id.ToString(CultureInfo.InvariantCulture);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        Dictionary<string, Domain.Images.ImageSize> sizes = await PosterSizes.ReadAsync(
            db, outdated.SelectMany(g => g).Select(f => f.Poster), cancellationToken).ConfigureAwait(false);
        int removed = 0;
        foreach (List<FilmEntity> group in outdated)
        {
            FilmEntity kept = group[0];
            foreach (FilmEntity film in group)
            {
                if (TitleNormalizer.LanguageVersion(film.Title) is { } version)
                {
                    await db.Showings.Where(s => s.FilmId == film.Id && s.Language == null)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.Language, version), cancellationToken).ConfigureAwait(false);
                }
            }

            foreach (FilmEntity film in group.Skip(1))
            {
                await db.Showings.Where(s => s.FilmId == film.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.FilmId, kept.Id), cancellationToken).ConfigureAwait(false);
                if (TitleNormalizer.PreferredTitle(kept.Title, film.Title) == film.Title)
                {
                    kept.Title = film.Title;
                    kept.TitleNormalized = film.TitleNormalized;
                }

                kept.OriginalTitle ??= film.OriginalTitle;
                // When the sizes say nothing, the poster of the film kept stays, as before.
                kept.Poster = PosterSizes.Better(film.Poster, kept.Poster, sizes);
                // A lookup is taken whole, with its date and its poster: a backdrop over none, or a lookup over none.
                if ((kept.Backdrop is null && film.Backdrop is not null)
                    || (kept.Backdrop is null && kept.BackdropFetchedAtUtc is null && film.BackdropFetchedAtUtc is not null))
                {
                    kept.Backdrop = film.Backdrop;
                    kept.BackdropFetchedAtUtc = film.BackdropFetchedAtUtc;
                    kept.CataloguePoster = film.CataloguePoster;
                    kept.CatalogueTitle = film.CatalogueTitle;
                }

                // The trailer checked last is taken whole, with its date and the synopsis of the same lookup.
                if (film.TrailerCheckedAtUtc is not null && (kept.TrailerCheckedAtUtc is null || film.TrailerCheckedAtUtc > kept.TrailerCheckedAtUtc))
                {
                    kept.TrailerKey = film.TrailerKey;
                    kept.TrailerLanguage = film.TrailerLanguage;
                    kept.CatalogueDescription = film.CatalogueDescription;
                    kept.TrailerCheckedAtUtc = film.TrailerCheckedAtUtc;
                }

                kept.Description ??= film.Description;
                kept.Director ??= film.Director;
                kept.DurationMinutes ??= film.DurationMinutes;
                kept.TmdbId ??= film.TmdbId;
                if (kept.GenresJson == "[]")
                {
                    kept.GenresJson = film.GenresJson;
                }

                // The other titles of the film removed find the film kept.
                await db.FilmAliases.Where(a => a.FilmId == film.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.FilmId, kept.Id), cancellationToken).ConfigureAwait(false);
                db.Films.Remove(film);
                removed++;
            }

            kept.TitleKey = TitleNormalizer.Key(kept.TitleNormalized);

            // So do the keys the films had, but the one the film kept has now.
            foreach (string key in group.Select(f => keysBefore[f]).Where(k => k != kept.TitleKey).Distinct(StringComparer.Ordinal))
            {
                await FilmAliases.RememberAsync(db, key, kept, cancellationToken).ConfigureAwait(false);
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return removed;
    }

    // The groups of films that are one film, each in the order the films were stored, that have more than one film or a
    // key that is not the key of the title the group will show.
    private static List<List<FilmEntity>> Outdated(List<FilmEntity> films)
    {
        films = [.. films.OrderBy(f => f.Id)];
        int[] parent = [.. Enumerable.Range(0, films.Count)];
        int Root(int i) => parent[i] == i ? i : parent[i] = Root(parent[i]);
        void Join(int a, int b) => parent[Math.Max(Root(a), Root(b))] = Math.Min(Root(a), Root(b));

        foreach (Func<FilmEntity, string> bucket in new Func<FilmEntity, string>[] { f => TitleNormalizer.Key(f.TitleNormalized), f => TitleNormalizer.MainKey(f.TitleNormalized) })
        {
            foreach (int[] same in Enumerable.Range(0, films.Count).GroupBy(i => bucket(films[i]), StringComparer.Ordinal).Select(g => g.ToArray()))
            {
                for (int a = 0; a < same.Length; a++)
                {
                    for (int b = a + 1; b < same.Length; b++)
                    {
                        FilmEntity x = films[same[a]], y = films[same[b]];
                        if (TitleMatcher.AreSameFilm(x.TitleNormalized, x.DurationMinutes, x.Director, y.TitleNormalized, y.DurationMinutes, y.Director))
                        {
                            Join(same[a], same[b]);
                        }
                    }
                }
            }
        }

        // One id in the catalogue: the films are compared only with the films of the same id.
        foreach (int[] same in Enumerable.Range(0, films.Count).Where(i => films[i].TmdbId is not null)
                     .GroupBy(i => films[i].TmdbId).Select(g => g.ToArray()))
        {
            for (int a = 0; a < same.Length; a++)
            {
                for (int b = a + 1; b < same.Length; b++)
                {
                    FilmEntity x = films[same[a]], y = films[same[b]];
                    if (TitleMatcher.AreSameCatalogueFilm(x.TitleNormalized, x.TmdbId, y.TitleNormalized, y.TmdbId))
                    {
                        Join(same[a], same[b]);
                    }
                }
            }
        }

        List<List<FilmEntity>> outdated = [];
        foreach (List<FilmEntity> group in Enumerable.Range(0, films.Count).GroupBy(Root).Select(g => g.Select(i => films[i]).ToList()))
        {
            string shown = group.Skip(1).Aggregate(group[0].Title, (current, film) => TitleNormalizer.PreferredTitle(current, film.Title));
            string normalized = group.First(f => f.Title == shown).TitleNormalized;
            if (group.Count > 1 || group[0].TitleKey != TitleNormalizer.Key(normalized))
            {
                outdated.Add(group);
            }
        }

        return outdated;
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
