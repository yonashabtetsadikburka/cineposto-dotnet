using System.Net;
using System.Net.Http.Headers;
using CinePosto.Domain.Models;

namespace CinePosto.Connectors.Pages;

/// <summary>
/// Asks the pages of one cinema website during one run: each address once, with a pause before every request after the
/// first. The User-Agent belongs to the <see cref="HttpClient"/>: no header imitates a browser.
/// </summary>
internal sealed class WebsiteReader(HttpClient httpClient, TimeProvider timeProvider, string cinemaSlug, string baseUrl, TimeSpan requestDelay)
{
    /// <summary>The pause of a run on a real website.</summary>
    public static readonly TimeSpan DefaultDelay = TimeSpan.FromSeconds(1);

    private bool _hasAsked;

    /// <summary>The text of a page. Throws <see cref="HttpRequestException"/> when the answer is not a success.</summary>
    public Task<string> ReadAsync(string url, CancellationToken cancellationToken) => ReadAsync(url, "text/html", cancellationToken);

    /// <summary>The text of an answer of the given media type, such as <c>application/json</c>.</summary>
    public async Task<string> ReadAsync(string url, string mediaType, CancellationToken cancellationToken)
    {
        if (_hasAsked)
        {
            await Task.Delay(requestDelay, timeProvider, cancellationToken).ConfigureAwait(false);
        }

        _hasAsked = true;
        using HttpRequestMessage request = new(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(mediaType));
        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"GET {url} failed with status {(int)response.StatusCode}.", null, response.StatusCode);
        }

        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>True when the website refused the request, so that the run must not go on asking it (NFR-07).</summary>
    public static bool IsRefusal(Exception exception) =>
        exception is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests };

    /// <summary>An address read in a page is not trusted: only the website of the cinema is asked.</summary>
    public bool IsOnTheSite(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? address)
        && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp)
        && address.IsDefaultPort
        && string.Equals(WithoutWww(address.Host), WithoutWww(new Uri(baseUrl).Host), StringComparison.OrdinalIgnoreCase);

    /// <summary>Describes a failure of this cinema.</summary>
    public ConnectorError NewError(string phase, Exception exception, string url) => new()
    {
        CinemaSlug = cinemaSlug,
        Timestamp = timeProvider.GetUtcNow(),
        ExceptionType = exception.GetType().Name,
        Phase = phase,
        Url = url,
        Detail = exception.Message,
    };

    private static string WithoutWww(string host) => host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
}
