using System.Net;
using System.Net.Http.Headers;
using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Images;

namespace CinePosto.Connectors.Images;

/// <summary>
/// Reads the size of a poster from the first <see cref="ImageSize.HeaderLength"/> bytes of its file. It asks for that
/// range only; a site that sends the whole file is read no further than that.
/// </summary>
public sealed class ImageSizeReader : IImageSizeReader
{
    /// <summary>The pause before each request after the first: the images are on the websites of the cinemas.</summary>
    public static readonly TimeSpan DefaultRequestDelay = TimeSpan.FromMilliseconds(500);

    private readonly HttpClient _httpClient;
    private readonly TimeSpan _requestDelay;
    private readonly TimeProvider _timeProvider;
    private bool _hasAsked;

    /// <summary>Creates a reader over the shared client of the scraper.</summary>
    public ImageSizeReader(HttpClient httpClient, TimeSpan? requestDelay = null, TimeProvider? timeProvider = null)
    {
        _httpClient = httpClient;
        _requestDelay = requestDelay ?? DefaultRequestDelay;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<ImageSizeLookup> ReadAsync(string url, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? address) || (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp))
        {
            return new ImageSizeLookup(ImageSizeLookupStatus.Unreadable);
        }

        if (_hasAsked)
        {
            await Task.Delay(_requestDelay, _timeProvider, cancellationToken).ConfigureAwait(false);
        }

        _hasAsked = true;
        try
        {
            using HttpRequestMessage request = new(HttpMethod.Get, address);
            request.Headers.Range = new RangeHeaderValue(0, ImageSize.HeaderLength - 1);
            request.Headers.Accept.ParseAdd("image/*");
            using HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return new ImageSizeLookup(ImageSizeLookupStatus.Refused, FailureType: $"HTTP {(int)response.StatusCode}");
            }

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                return new ImageSizeLookup(ImageSizeLookupStatus.Unreadable);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new ImageSizeLookup(ImageSizeLookupStatus.Failed, FailureType: $"HTTP {(int)response.StatusCode}");
            }

            byte[] header = new byte[ImageSize.HeaderLength];
            int length = 0;
            await using Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            while (length < header.Length)
            {
                int read = await body.ReadAsync(header.AsMemory(length), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                length += read;
            }

            return ImageSize.TryRead(header.AsSpan(0, length), out ImageSize size)
                ? new ImageSizeLookup(ImageSizeLookupStatus.Found, size)
                : new ImageSizeLookup(ImageSizeLookupStatus.Unreadable);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            // A network error or a time-out. The message is not kept: only the type.
            return new ImageSizeLookup(ImageSizeLookupStatus.Failed, FailureType: ex.GetType().Name);
        }
    }
}
