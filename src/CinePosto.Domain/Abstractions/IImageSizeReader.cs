using CinePosto.Domain.Images;

namespace CinePosto.Domain.Abstractions;

/// <summary>Reads the size of an image from the start of its file.</summary>
public interface IImageSizeReader
{
    /// <summary>
    /// Asks for the start of the image at the address. A failure is reported in the result, not thrown; only cancelling
    /// the token throws.
    /// </summary>
    Task<ImageSizeLookup> ReadAsync(string url, CancellationToken cancellationToken);
}

/// <summary>How reading the size of an image ended.</summary>
public enum ImageSizeLookupStatus
{
    /// <summary>The size was read.</summary>
    Found,

    /// <summary>The address answered with something that is not an image of a known format, or with no image (404).</summary>
    Unreadable,

    /// <summary>This request failed: nothing is known about the image.</summary>
    Failed,

    /// <summary>The site refuses the requests (401, 403, 429): asking it again would not help now.</summary>
    Refused,
}

/// <summary>The result of reading the size of an image. Only <see cref="ImageSizeLookupStatus.Found"/> has a size.</summary>
public sealed record ImageSizeLookup(ImageSizeLookupStatus Status, ImageSize? Size = null, string? FailureType = null);
