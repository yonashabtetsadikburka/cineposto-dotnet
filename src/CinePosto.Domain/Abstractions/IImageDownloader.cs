using CinePosto.Domain.Images;

namespace CinePosto.Domain.Abstractions;

/// <summary>Downloads an image whole, so that it can be kept.</summary>
public interface IImageDownloader
{
    /// <summary>
    /// Downloads the image at the address. A failure is reported in the result, not thrown; only cancelling the token
    /// throws.
    /// </summary>
    Task<ImageDownload> DownloadAsync(string url, CancellationToken cancellationToken);
}

/// <summary>How downloading an image ended.</summary>
public enum ImageDownloadStatus
{
    /// <summary>The image was downloaded and is one that is kept.</summary>
    Found,

    /// <summary>The address answered with no image (404), with something that is not an image, or with a file too large.</summary>
    Unreadable,

    /// <summary>This request failed: nothing is known about the image.</summary>
    Failed,

    /// <summary>The site refuses the requests (401, 403, 429): asking it again would not help now.</summary>
    Refused,
}

/// <summary>The result of downloading an image. Only <see cref="ImageDownloadStatus.Found"/> has an image.</summary>
public sealed record ImageDownload(ImageDownloadStatus Status, StoredImage? Image = null, string? FailureType = null);
