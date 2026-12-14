using System.Net.Http.Headers;
using CinePosto.Domain.Models;

namespace CinePosto.Connectors.SchemaOrg;

/// <summary>
/// Connector of the cinemas whose website marks up its showtimes with schema.org. Port of the connectors of the Python
/// project, which differ only in the addresses: see <see cref="SchemaOrgOptions"/>.
/// </summary>
/// <remarks>
/// Deviations from the Python code: each address is asked once (no retry), the first page of a film that fails ends the
/// search for synopses of the run, and a showing without its own link points to the page it was read from.
/// </remarks>
public sealed class SchemaOrgConnector : ICinemaConnector
{
    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly SchemaOrgOptions _options;

    /// <summary>Creates the connector of one cinema with the given transport, clock and settings.</summary>
    public SchemaOrgConnector(HttpClient httpClient, SchemaOrgOptions options, TimeProvider? timeProvider = null)
    {
        _httpClient = httpClient;
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public string CinemaSlug => _options.CinemaSlug;

    /// <inheritdoc />
    public string CinemaName => _options.CinemaName;

    /// <inheritdoc />
    public async Task<ScrapeResult> ScrapeAsync(DateOnly today, IReadOnlyList<DateOnly>? dates, CancellationToken cancellationToken)
    {
        string url = _options.ProgrammeUrl;
        IReadOnlyList<ScrapedFilm> found;
        try
        {
            found = await ReadProgrammeAsync(url, cancellationToken).ConfigureAwait(false);
            if (found.Count == 0 && _options.FallbackUrl is not null)
            {
                url = _options.FallbackUrl;
                await PauseAsync(cancellationToken).ConfigureAwait(false);
                found = await ReadProgrammeAsync(url, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new ScrapeResult { Errors = [NewError("scrape", ex, url)] };
        }

        List<ScrapedFilm> films = KeepDays(found, dates);
        List<ConnectorError> errors = [];
        if (_options.ReadsFilmPages)
        {
            await CompleteSynopsesAsync(films, errors, cancellationToken).ConfigureAwait(false);
        }

        return new ScrapeResult
        {
            Films = [.. films.Select(film => film with { Showings = [.. film.Showings.Select(s => s with { SourceUrl = s.SourceUrl ?? url })] })],
            Errors = errors,
        };
    }

    private async Task<IReadOnlyList<ScrapedFilm>> ReadProgrammeAsync(string url, CancellationToken cancellationToken) =>
        SchemaOrgExtractor.Extract(await FetchAsync(url, cancellationToken).ConfigureAwait(false), _options.BaseUrl, CinemaSlug);

    private static List<ScrapedFilm> KeepDays(IReadOnlyList<ScrapedFilm> films, IReadOnlyList<DateOnly>? dates) => dates is null || dates.Count == 0
        ? [.. films]
        : [.. films.Select(film => film with { Showings = [.. film.Showings.Where(s => dates.Contains(s.Date))] }).Where(film => film.Showings.Count > 0)];

    // The programme page often has only a catchphrase: the synopsis is in the page of the film. It is an extra, so a
    // failure is recorded and the showings are kept.
    private async Task CompleteSynopsesAsync(List<ScrapedFilm> films, List<ConnectorError> errors, CancellationToken cancellationToken)
    {
        for (int i = 0; i < films.Count; i++)
        {
            string? url = films[i].Showings[0].SourceUrl;
            if (!SynopsisReader.IsWeak(films[i].Description) || !IsOnTheSite(url))
            {
                continue;
            }

            try
            {
                await PauseAsync(cancellationToken).ConfigureAwait(false);
                string? synopsis = SynopsisReader.Read(await FetchAsync(url!, cancellationToken).ConfigureAwait(false));
                films[i] = films[i] with { Description = SynopsisReader.Fuller(synopsis, films[i].Description) };
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                errors.Add(NewError("detail", ex, url!));
                return;
            }
        }
    }

    // The address comes from the page, so it is not trusted: only the website of the cinema is asked.
    private bool IsOnTheSite(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? address)
        && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp)
        && address.IsDefaultPort
        && string.Equals(WithoutWww(address.Host), WithoutWww(new Uri(_options.BaseUrl).Host), StringComparison.OrdinalIgnoreCase);

    private static string WithoutWww(string host) => host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;

    private Task PauseAsync(CancellationToken cancellationToken) => Task.Delay(_options.RequestDelay, _timeProvider, cancellationToken);

    // One attempt per address. The User-Agent belongs to the HttpClient: no header imitates a browser.
    private async Task<string> FetchAsync(string url, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"GET {url} failed with status {(int)response.StatusCode}.");
        }

        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private ConnectorError NewError(string phase, Exception exception, string url) => new()
    {
        CinemaSlug = CinemaSlug,
        Timestamp = _timeProvider.GetUtcNow(),
        ExceptionType = exception.GetType().Name,
        Phase = phase,
        Url = url,
        Detail = exception.Message,
    };
}
