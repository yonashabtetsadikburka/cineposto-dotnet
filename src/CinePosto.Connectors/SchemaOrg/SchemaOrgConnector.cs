using CinePosto.Connectors.Pages;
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
        WebsiteReader site = new(_httpClient, _timeProvider, CinemaSlug, _options.BaseUrl, _options.RequestDelay);
        string url = _options.ProgrammeUrl;
        IReadOnlyList<ScrapedFilm> found;
        try
        {
            found = await ReadProgrammeAsync(site, url, cancellationToken).ConfigureAwait(false);
            if (found.Count == 0 && _options.FallbackUrl is not null)
            {
                url = _options.FallbackUrl;
                found = await ReadProgrammeAsync(site, url, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new ScrapeResult { Errors = [site.NewError("scrape", ex, url)] };
        }

        List<ScrapedFilm> films = FilmList.KeepDays(found, dates);
        List<ConnectorError> errors = [];
        if (_options.ReadsFilmPages)
        {
            await SynopsisReader.CompleteAsync(site, films, errors, cancellationToken).ConfigureAwait(false);
        }

        return new ScrapeResult
        {
            Films = FilmList.WithLinks(films, url),
            Errors = errors,
        };
    }

    private async Task<IReadOnlyList<ScrapedFilm>> ReadProgrammeAsync(WebsiteReader site, string url, CancellationToken cancellationToken) =>
        SchemaOrgExtractor.Extract(await site.ReadAsync(url, cancellationToken).ConfigureAwait(false), _options.BaseUrl, CinemaSlug);
}
