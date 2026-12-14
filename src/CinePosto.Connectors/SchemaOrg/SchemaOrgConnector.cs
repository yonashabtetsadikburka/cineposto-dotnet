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
            await CompleteSynopsesAsync(site, films, errors, cancellationToken).ConfigureAwait(false);
        }

        return new ScrapeResult
        {
            Films = FilmList.WithLinks(films, url),
            Errors = errors,
        };
    }

    private async Task<IReadOnlyList<ScrapedFilm>> ReadProgrammeAsync(WebsiteReader site, string url, CancellationToken cancellationToken) =>
        SchemaOrgExtractor.Extract(await site.ReadAsync(url, cancellationToken).ConfigureAwait(false), _options.BaseUrl, CinemaSlug);

    // The programme page often has only a catchphrase: the synopsis is in the page of the film. It is an extra, so a
    // failure is recorded and the showings are kept.
    private async Task CompleteSynopsesAsync(WebsiteReader site, List<ScrapedFilm> films, List<ConnectorError> errors, CancellationToken cancellationToken)
    {
        for (int i = 0; i < films.Count; i++)
        {
            string? url = films[i].Showings[0].SourceUrl;
            if (!SynopsisReader.IsWeak(films[i].Description) || !site.IsOnTheSite(url))
            {
                continue;
            }

            try
            {
                string? synopsis = SynopsisReader.Read(await site.ReadAsync(url!, cancellationToken).ConfigureAwait(false));
                films[i] = films[i] with { Description = SynopsisReader.Fuller(synopsis, films[i].Description) };
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                errors.Add(site.NewError("detail", ex, url!));
                return;
            }
        }
    }
}
