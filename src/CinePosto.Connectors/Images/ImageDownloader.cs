using System.Net;
using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Images;

namespace CinePosto.Connectors.Images;

/// <summary>
/// Downloads an image whole, to keep it: at most <see cref="ImageFile.MaxBytes"/>, and only a format that every browser
/// shows, recognised from the bytes (<see cref="ImageFile.ContentTypeOf"/>). The bytes are kept as they are.
/// </summary>
public sealed class ImageDownloader : IImageDownloader
{
    /// <summary>The pause before each request after the first: the images are on the websites of the cinemas.</summary>
    public static readonly TimeSpan DefaultRequestDelay = TimeSpan.FromMilliseconds(500);

    private readonly HttpClient _httpClient;
    private readonly TimeSpan _requestDelay;
    private readonly TimeProvider _timeProvider;
    private bool _hasAsked;

    /// <summary>Creates a downloader over the shared client of the scraper.</summary>
    public ImageDownloader(HttpClient httpClient, TimeSpan? requestDelay = null, TimeProvider? timeProvider = null)
    {
        _httpClient = httpClient;
        _requestDelay = requestDelay ?? DefaultRequestDelay;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<ImageDownload> DownloadAsync(string url, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? address) || (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp))
        {
            return new ImageDownload(ImageDownloadStatus.Unreadable);
        }

        if (_hasAsked)
        {
            await Task.Delay(_requestDelay, _timeProvider, cancellationToken).ConfigureAwait(false);
        }

        _hasAsked = true;
        try
        {
            using HttpRequestMessage request = new(HttpMethod.Get, address);
            request.Headers.Accept.ParseAdd("image/*");
            using HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return new ImageDownload(ImageDownloadStatus.Refused, FailureType: $"HTTP {(int)response.StatusCode}");
            }

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                return new ImageDownload(ImageDownloadStatus.Unreadable);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new ImageDownload(ImageDownloadStatus.Failed, FailureType: $"HTTP {(int)response.StatusCode}");
            }

            if (response.Content.Headers.ContentLength > ImageFile.MaxBytes)
            {
                return new ImageDownload(ImageDownloadStatus.Unreadable);
            }

            // One byte more than allowed tells a file that is too large, whatever the headers said.
            byte[] buffer = new byte[ImageFile.MaxBytes + 1];
            int length = 0;
            await using Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            while (length < buffer.Length)
            {
                int read = await body.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                length += read;
            }

            StoredImage? image = length <= ImageFile.MaxBytes ? ImageFile.From(buffer[..length]) : null;
            return image is null ? new ImageDownload(ImageDownloadStatus.Unreadable) : new ImageDownload(ImageDownloadStatus.Found, image);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            // A network error or a time-out. The message is not kept: only the type.
            return new ImageDownload(ImageDownloadStatus.Failed, FailureType: ex.GetType().Name);
        }
    }
}
