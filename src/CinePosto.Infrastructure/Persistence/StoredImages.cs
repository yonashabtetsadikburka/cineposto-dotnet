using CinePosto.Domain.Images;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Persistence;

/// <summary>The kept copies of the images of the films (<see cref="ImageEntity"/>).</summary>
internal static class StoredImages
{
    /// <summary>The keys of the kept copies of the given addresses; an address without a copy is missing.</summary>
    public static async Task<Dictionary<string, string>> KeysAsync(CinePostoDbContext db, IEnumerable<string?> urls, CancellationToken cancellationToken)
    {
        List<string> wanted = [.. urls.OfType<string>().Distinct(StringComparer.Ordinal)];
        if (wanted.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        return await db.Images.AsNoTracking()
            .Where(i => wanted.Contains(i.Url) && i.Key != null)
            .ToDictionaryAsync(i => i.Url, i => i.Key!, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>The key of the copy of an address, or null.</summary>
    public static string? KeyOf(string? url, IReadOnlyDictionary<string, string> keys) =>
        url is not null && keys.TryGetValue(url, out string? key) ? key : null;

    public static async Task<IReadOnlyList<string>> ToFetchAsync(
        CinePostoDbContext db, DateTimeOffset refreshBefore, DateTimeOffset unreadableBefore, CancellationToken cancellationToken)
    {
        List<string> wanted = [.. (await db.Films.AsNoTracking()
                .Where(f => db.Showings.Any(s => s.FilmId == f.Id))
                .Select(f => new { f.Poster, f.CataloguePoster, f.Backdrop })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .SelectMany(f => new[] { f.Poster, f.CataloguePoster, f.Backdrop })
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
        DateTime refresh = refreshBefore.UtcDateTime;
        DateTime unreadable = unreadableBefore.UtcDateTime;
        HashSet<string> current = [.. await db.Images.AsNoTracking()
            .Where(i => wanted.Contains(i.Url) && (i.Key != null ? i.FetchedAtUtc >= refresh : i.FetchedAtUtc >= unreadable))
            .Select(i => i.Url)
            .ToListAsync(cancellationToken).ConfigureAwait(false)];
        return [.. wanted.Where(url => !current.Contains(url))];
    }

    public static async Task SaveAsync(CinePostoDbContext db, string url, StoredImage? image, DateTimeOffset fetchedAt, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        ImageEntity? row = await db.Images.FindAsync([url], cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            row = new ImageEntity { Url = url };
            db.Images.Add(row);
        }

        // An address that no longer gives an image loses its copy too.
        row.Key = image?.Key;
        row.ContentType = image?.ContentType;
        row.Bytes = image?.Bytes;
        row.FetchedAtUtc = fetchedAt.UtcDateTime;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<int> PurgeAsync(CinePostoDbContext db, DateTimeOffset keptBefore, CancellationToken cancellationToken)
    {
        HashSet<string> used = [.. (await db.Films.AsNoTracking()
                .Select(f => new { f.Poster, f.CataloguePoster, f.Backdrop })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .SelectMany(f => new[] { f.Poster, f.CataloguePoster, f.Backdrop })
            .OfType<string>()];
        DateTime before = keptBefore.UtcDateTime;
        List<string> gone = [.. (await db.Images.AsNoTracking()
                .Select(i => new { i.Url, i.FetchedAtUtc })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(i => !used.Contains(i.Url) || i.FetchedAtUtc < before)
            .Select(i => i.Url)];
        if (gone.Count == 0)
        {
            return 0;
        }

        return await db.Images.Where(i => gone.Contains(i.Url)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<StoredImage?> GetAsync(CinePostoDbContext db, string key, CancellationToken cancellationToken)
    {
        if (!ImageFile.IsKey(key))
        {
            return null;
        }

        var row = await db.Images.AsNoTracking()
            .Where(i => i.Key == key && i.Bytes != null && i.ContentType != null)
            .Select(i => new { i.ContentType, i.Bytes })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return row is null ? null : new StoredImage(key, row.ContentType!, row.Bytes!);
    }
}
