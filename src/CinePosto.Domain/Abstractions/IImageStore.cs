using CinePosto.Domain.Images;

namespace CinePosto.Domain.Abstractions;

/// <summary>
/// Keeps the images of the films (posters and wide images), so that the pages show them from CinePosto and not from the
/// sites they come from.
/// </summary>
public interface IImageStore
{
    /// <summary>
    /// The addresses of the images of the films that have showings which are not kept, were kept before
    /// <paramref name="refreshBefore"/>, or could not be read before <paramref name="unreadableBefore"/>.
    /// </summary>
    Task<IReadOnlyList<string>> GetImagesToFetchAsync(DateTimeOffset refreshBefore, DateTimeOffset unreadableBefore, CancellationToken cancellationToken);

    /// <summary>Keeps the image of an address, or notes that it could not be read (<see langword="null"/>).</summary>
    Task SaveImageAsync(string url, StoredImage? image, DateTimeOffset fetchedAt, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the images that no film uses any more, and those kept before <paramref name="keptBefore"/>. Returns how
    /// many were deleted.
    /// </summary>
    Task<int> PurgeImagesAsync(DateTimeOffset keptBefore, CancellationToken cancellationToken);
}

/// <summary>Reads a kept image by its key (<see cref="ImageFile.KeyOf"/>).</summary>
public interface IImageReader
{
    /// <summary>The image with the key, or <see langword="null"/> when none is kept.</summary>
    Task<StoredImage?> GetImageAsync(string key, CancellationToken cancellationToken);
}
