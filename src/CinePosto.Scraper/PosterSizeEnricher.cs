using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Images;
using CinePosto.Domain.Models;

namespace CinePosto.Scraper;

/// <summary>
/// Reads the size of the posters of a scrape result before it is stored, so that of two posters of one film the store
/// keeps the better one. Each image is read once; one that could not be read is tried again after
/// <see cref="UnreadableRetryAfter"/>. It never makes a run fail.
/// </summary>
internal sealed class PosterSizeEnricher
{
    /// <summary>How long an image that could not be read is left alone.</summary>
    public static readonly TimeSpan UnreadableRetryAfter = TimeSpan.FromDays(30);

    private readonly IPosterSizeStore _store;
    private readonly IImageSizeReader _reader;
    private readonly TimeProvider _clock;
    private readonly HashSet<string> _refusingHosts = new(StringComparer.OrdinalIgnoreCase);
    private int _measured;
    private int _unreadable;
    private int _failed;
    private string? _lastFailure;

    public PosterSizeEnricher(IPosterSizeStore store, IImageSizeReader reader, TimeProvider clock)
    {
        _store = store;
        _reader = reader;
        _clock = clock;
    }

    /// <summary>One line with what was read in the run.</summary>
    public string Summary =>
        $"posters measured={_measured} unreadable={_unreadable} failed={_failed}" + (_lastFailure is null ? string.Empty : $" last_failure={_lastFailure}");

    /// <summary>
    /// Reads the posters of the result that have no stored size. A site that refuses a request (401, 403, 429) is not
    /// asked again in the run.
    /// </summary>
    public async Task MeasureAsync(ScrapeResult result, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> todo = await _store.GetPostersToMeasureAsync(
            result.Films.Select(f => f.Poster).OfType<string>(), _clock.GetUtcNow() - UnreadableRetryAfter, cancellationToken).ConfigureAwait(false);
        foreach (string url in todo)
        {
            string host = Uri.TryCreate(url, UriKind.Absolute, out Uri? address) ? address.Host : string.Empty;
            if (_refusingHosts.Contains(host))
            {
                continue;
            }

            ImageSizeLookup lookup = await _reader.ReadAsync(url, cancellationToken).ConfigureAwait(false);
            switch (lookup.Status)
            {
                case ImageSizeLookupStatus.Found:
                    await _store.SavePosterSizeAsync(url, lookup.Size, _clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
                    _measured++;
                    break;
                case ImageSizeLookupStatus.Unreadable:
                    await _store.SavePosterSizeAsync(url, null, _clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
                    _unreadable++;
                    break;
                case ImageSizeLookupStatus.Refused:
                    _refusingHosts.Add(host);
                    _failed++;
                    _lastFailure = lookup.FailureType;
                    break;
                default:
                    _failed++;
                    _lastFailure = lookup.FailureType;
                    break;
            }
        }
    }
}
