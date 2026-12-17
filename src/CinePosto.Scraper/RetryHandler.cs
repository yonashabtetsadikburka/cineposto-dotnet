using System.Net;

namespace CinePosto.Scraper;

/// <summary>
/// Retries the requests of the live mode that failed for a passing reason (NFR-04): up to <see cref="MaxAttempts"/>
/// attempts, waiting <see cref="FirstWait"/> and then twice as long. Only reads (GET and HEAD) are retried, after a
/// network error, a timeout of the attempt, or a status 408, 500, 502, 503 or 504. The timeout of an attempt covers the
/// body too (<see cref="DeadlineContent"/>): a body that is late or breaks is an error for whoever reads it, not a retry.
/// </summary>
/// <remarks>
/// A site that refuses a request (401, 403, 429) is never asked again during the run: its later requests fail at once,
/// without being sent, so that the scraper stops for that site (requirements, section 9). The hosts in
/// <c>noRetryHosts</c> are never retried.
/// </remarks>
internal sealed class RetryHandler : DelegatingHandler
{
    /// <summary>Attempts of one request, the first included.</summary>
    public const int MaxAttempts = 3;

    /// <summary>Wait before the second attempt; each later wait is twice the one before.</summary>
    public static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(2);

    private static readonly HashSet<HttpStatusCode> Passing =
    [
        HttpStatusCode.RequestTimeout,
        HttpStatusCode.InternalServerError,
        HttpStatusCode.BadGateway,
        HttpStatusCode.ServiceUnavailable,
        HttpStatusCode.GatewayTimeout,
    ];

    private static readonly HashSet<HttpStatusCode> Refusals =
    [
        HttpStatusCode.Unauthorized,
        HttpStatusCode.Forbidden,
        HttpStatusCode.TooManyRequests,
    ];

    private readonly TimeSpan _attemptTimeout;
    private readonly TimeProvider _clock;
    private readonly HashSet<string> _noRetryHosts;
    private readonly Dictionary<string, HttpStatusCode> _refusingHosts = new(StringComparer.OrdinalIgnoreCase);

    public RetryHandler(HttpMessageHandler inner, TimeSpan attemptTimeout, TimeProvider clock, IEnumerable<string> noRetryHosts)
        : base(inner)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(attemptTimeout, TimeSpan.Zero);
        _attemptTimeout = attemptTimeout;
        _clock = clock;
        _noRetryHosts = new HashSet<string>(noRetryHosts, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The hosts that refused a request during the run.</summary>
    public IReadOnlyCollection<string> RefusingHosts
    {
        get
        {
            lock (_refusingHosts)
            {
                return [.. _refusingHosts.Keys];
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string host = request.RequestUri?.IdnHost ?? string.Empty;
        HttpStatusCode? refused = RefusalOf(host);
        if (refused is not null)
        {
            throw new HttpRequestException(
                $"{request.Method} {request.RequestUri} not sent: {host} refused a request earlier in this run.", null, refused);
        }

        bool retried = (request.Method == HttpMethod.Get || request.Method == HttpMethod.Head) && !_noRetryHosts.Contains(host);
        int attempts = retried ? MaxAttempts : 1;
        TimeSpan wait = FirstWait;
        for (int attempt = 1; ; attempt++)
        {
            bool last = attempt == attempts;
            CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            bool handedOver = false;
            timeout.CancelAfter(_attemptTimeout);
            try
            {
                HttpResponseMessage response = await base.SendAsync(request, timeout.Token).ConfigureAwait(false);
                if (Refusals.Contains(response.StatusCode))
                {
                    lock (_refusingHosts)
                    {
                        _refusingHosts.TryAdd(host, response.StatusCode);
                    }
                }

                if (last || !Passing.Contains(response.StatusCode))
                {
                    response.Content = new DeadlineContent(response.Content, timeout);
                    handedOver = true;
                    return response;
                }

                response.Dispose();
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                if (last)
                {
                    // As HttpClient reports a timeout: a TaskCanceledException that is not a cancellation of the run.
                    throw new TaskCanceledException(
                        $"{request.Method} {request.RequestUri} timed out after {attempts} attempt(s) of {_attemptTimeout.TotalSeconds:0} s.",
                        new TimeoutException(ex.Message, ex));
                }
            }
            catch (HttpRequestException ex) when (!last && ex.InnerException is not AddressNotAllowedException)
            {
                // A network error: the next attempt may get through.
            }
            finally
            {
                if (!handedOver)
                {
                    timeout.Dispose();
                }
            }

            await Task.Delay(wait, _clock, cancellationToken).ConfigureAwait(false);
            wait *= 2;
        }
    }

    private HttpStatusCode? RefusalOf(string host)
    {
        lock (_refusingHosts)
        {
            return _refusingHosts.TryGetValue(host, out HttpStatusCode status) ? status : null;
        }
    }
}
