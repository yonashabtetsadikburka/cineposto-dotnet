using CinePosto.Domain.Images;
using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Persistence;

/// <summary>Chooses the poster of a film by the stored sizes of the images (<see cref="PosterChoice"/>).</summary>
internal static class PosterSizes
{
    /// <summary>The stored sizes of the given addresses; an address without a readable size is missing.</summary>
    public static async Task<Dictionary<string, ImageSize>> ReadAsync(CinePostoDbContext db, IEnumerable<string?> urls, CancellationToken cancellationToken)
    {
        List<string> wanted = [.. urls.OfType<string>().Distinct(StringComparer.Ordinal)];
        if (wanted.Count == 0)
        {
            return new Dictionary<string, ImageSize>(StringComparer.Ordinal);
        }

        return await db.PosterSizes.AsNoTracking()
            .Where(p => wanted.Contains(p.Url) && p.Width != null && p.Height != null)
            .ToDictionaryAsync(p => p.Url, p => new ImageSize(p.Width!.Value, p.Height!.Value), StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>The poster to show of the current one and a candidate, either of which can be missing.</summary>
    public static string? Better(string? current, string? candidate, IReadOnlyDictionary<string, ImageSize> sizes)
    {
        if (current is null || candidate is null || current == candidate)
        {
            return candidate ?? current;
        }

        return PosterChoice.PrefersCandidate(SizeOf(current), SizeOf(candidate)) ? candidate : current;

        ImageSize? SizeOf(string url) => sizes.TryGetValue(url, out ImageSize size) ? size : null;
    }
}
