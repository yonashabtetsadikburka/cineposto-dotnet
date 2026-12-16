using CinePosto.Domain.Images;

namespace CinePosto.Domain.Abstractions;

/// <summary>
/// Keeps the sizes of the posters, so that each image is asked once, and of two posters of one film the better one is
/// shown.
/// </summary>
public interface IPosterSizeStore
{
    /// <summary>
    /// The addresses, among those given, whose size is not stored, or whose image could not be read before the given
    /// moment.
    /// </summary>
    Task<IReadOnlyList<string>> GetPostersToMeasureAsync(IEnumerable<string> urls, DateTimeOffset unreadableBefore, CancellationToken cancellationToken);

    /// <summary>Stores the size of a poster, or <see langword="null"/> when its image could not be read.</summary>
    Task SavePosterSizeAsync(string url, ImageSize? size, DateTimeOffset checkedAt, CancellationToken cancellationToken);
}
