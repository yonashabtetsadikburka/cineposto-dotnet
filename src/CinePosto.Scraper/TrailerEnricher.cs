using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Models;

namespace CinePosto.Scraper;

/// <summary>
/// Checks the trailer of every film with showings, after the cinemas have been scraped: what the catalogue answers
/// replaces what was stored, so a trailer it no longer has goes. It never makes a run fail.
/// </summary>
internal sealed class TrailerEnricher
{
    /// <summary>A film checked more recently than this is not asked again in the same day.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(20);

    /// <summary>
    /// A trailer, or a synopsis of the catalogue, not confirmed for this long is deleted, also without a token: the
    /// catalogue terms allow 6 months, and the terms of YouTube ask that its data are refreshed within 30 days.
    /// </summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    /// <summary>After this many failures in a row the catalogue is taken to be unreachable.</summary>
    public const int MaxFailuresInARow = 3;

    private readonly ITrailerStore _store;
    private readonly ITrailerProvider _provider;
    private readonly TimeProvider _clock;
    private readonly TextWriter _output;

    public TrailerEnricher(ITrailerStore store, ITrailerProvider provider, TimeProvider clock, TextWriter output)
    {
        _store = store;
        _provider = provider;
        _clock = clock;
        _output = output;
    }

    /// <summary>
    /// Asks the trailer of every film not checked today and stores the answer, with the synopsis of the catalogue, also
    /// when it is "none". A failed lookup keeps what was stored, until it expires. Stops when the catalogue refuses the
    /// requests.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Film> films = await _store.GetFilmsToCheckTrailerAsync(_clock.GetUtcNow() - CheckEvery, cancellationToken).ConfigureAwait(false);
        int found = 0;
        int none = 0;
        int failed = 0;
        int failuresInARow = 0;
        string stopped = string.Empty;
        string? failureType = null;

        foreach (Film film in films)
        {
            TrailerLookup lookup = await _provider.FindAsync(film.Title, cancellationToken).ConfigureAwait(false);
            if (lookup.Status is BackdropLookupStatus.Found or BackdropLookupStatus.NotFound)
            {
                bool hasTrailer = lookup.Status == BackdropLookupStatus.Found;
                await _store.SaveTrailerAsync(
                    film.Id, hasTrailer ? lookup.Key : null, hasTrailer ? lookup.Language : null, lookup.TmdbId, lookup.Overview, _clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
                failuresInARow = 0;
                if (hasTrailer)
                {
                    found++;
                }
                else
                {
                    none++;
                }

                continue;
            }

            failed++;
            failuresInARow++;
            failureType = lookup.FailureType;
            if (lookup.Status == BackdropLookupStatus.Refused)
            {
                stopped = " stopped=refused";
                break;
            }

            if (failuresInARow == MaxFailuresInARow)
            {
                stopped = " stopped=failures";
                break;
            }
        }

        string type = failureType is null ? string.Empty : $" last_failure={failureType}";
        _output.WriteLine($"trailers films={films.Count} found={found} none={none} failed={failed}{type}{stopped}");
    }
}
