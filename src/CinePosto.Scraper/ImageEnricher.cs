using CinePosto.Domain.Abstractions;

namespace CinePosto.Scraper;

/// <summary>
/// Keeps a copy of the posters and wide images of the films that have showings, so that the pages never load an image
/// from another site. A copy is downloaded again after <see cref="RefreshAfter"/> and deleted after <see cref="MaxAge"/>
/// (the terms of TMDB allow no cache longer than six months), or as soon as no film uses it. An image that could not be
/// read is asked again after <see cref="UnreadableRetryAfter"/>. It never makes a run fail.
/// </summary>
internal sealed class ImageEnricher
{
    /// <summary>How old a copy may get before it is downloaded again.</summary>
    public static readonly TimeSpan RefreshAfter = TimeSpan.FromDays(90);

    /// <summary>How old a copy may ever be: after this it is deleted, also when it could not be downloaded again.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(180);

    /// <summary>How long an image that could not be read is left alone.</summary>
    public static readonly TimeSpan UnreadableRetryAfter = TimeSpan.FromDays(30);

    private readonly IImageStore _store;
    private readonly IImageDownloader _downloader;
    private readonly TimeProvider _clock;
    private readonly TextWriter _output;
    private readonly IReadOnlyList<Uri> _excluded;

    /// <summary>The images under <paramref name="excluded"/> are never downloaded.</summary>
    public ImageEnricher(IImageStore store, IImageDownloader downloader, TimeProvider clock, TextWriter output, IReadOnlyList<Uri>? excluded = null)
    {
        _store = store;
        _downloader = downloader;
        _clock = clock;
        _output = output;
        _excluded = excluded ?? [];
    }

    /// <summary>
    /// True when the address is under one of the places: the same site (with or without <c>www.</c>) and a path that
    /// starts with the path of the place.
    /// </summary>
    public static bool IsUnder(string url, IEnumerable<Uri> places)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? address))
        {
            return false;
        }

        string host = SiteOf(address);
        return places.Any(p => string.Equals(SiteOf(p), host, StringComparison.OrdinalIgnoreCase)
            && address.AbsolutePath.StartsWith(p.AbsolutePath, StringComparison.OrdinalIgnoreCase));

        static string SiteOf(Uri uri) => uri.IdnHost.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.IdnHost[4..] : uri.IdnHost;
    }

    /// <summary>
    /// Deletes the copies that are too old or unused, then downloads the missing ones. A site that refuses a request
    /// (401, 403, 429) is not asked again in the run. Writes one line with what was done.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = _clock.GetUtcNow();
        int purged = await _store.PurgeImagesAsync(now - MaxAge, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> todo = await _store.GetImagesToFetchAsync(now - RefreshAfter, now - UnreadableRetryAfter, cancellationToken).ConfigureAwait(false);

        HashSet<string> refusingHosts = new(StringComparer.OrdinalIgnoreCase);
        int kept = 0;
        int unreadable = 0;
        int failed = 0;
        int excluded = 0;
        string? lastFailure = null;
        foreach (string url in todo)
        {
            if (IsUnder(url, _excluded))
            {
                excluded++;
                continue;
            }

            string host = Uri.TryCreate(url, UriKind.Absolute, out Uri? address) ? address.Host : string.Empty;
            if (refusingHosts.Contains(host))
            {
                continue;
            }

            ImageDownload download = await _downloader.DownloadAsync(url, cancellationToken).ConfigureAwait(false);
            switch (download.Status)
            {
                case ImageDownloadStatus.Found:
                    await _store.SaveImageAsync(url, download.Image, _clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
                    kept++;
                    break;
                case ImageDownloadStatus.Unreadable:
                    await _store.SaveImageAsync(url, null, _clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
                    unreadable++;
                    break;
                case ImageDownloadStatus.Refused:
                    refusingHosts.Add(host);
                    failed++;
                    lastFailure = download.FailureType;
                    break;
                default:
                    failed++;
                    lastFailure = download.FailureType;
                    break;
            }
        }

        await _output.WriteLineAsync(
            $"images kept={kept} unreadable={unreadable} failed={failed} excluded={excluded} purged={purged}"
            + (lastFailure is null ? string.Empty : $" last_failure={lastFailure}")).ConfigureAwait(false);
    }
}
