using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Connectors.Pages;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;

namespace CinePosto.Connectors.PostModernissimo;

/// <summary>
/// Connector of PostModernissimo, in Perugia. Port of the connector of the Python project. The home page has the films and
/// their showings in its data (see <see cref="PostModernissimoPayload"/>). The page of each film is asked too: the home
/// page can be some hours behind it, so the start times of the film page win.
/// </summary>
/// <remarks>
/// <para>Deviations from the Python code:</para>
/// <list type="bullet">
/// <item>Each page is asked once, also when both the synopsis and the start times come from it, and there is no retry.</item>
/// <item>A film page that fails is always an error, also when only its start times are missing.</item>
/// <item>When the website refuses a request, no other one is made: what the home page said is kept.</item>
/// <item>A home page with films and no readable data is an error, so that the stored showings are kept.</item>
/// <item>The words that tell an event from a film are whole words: "live" does not match "Oliver".</item>
/// </list>
/// </remarks>
public sealed partial class PostModernissimoConnector : ICinemaConnector
{
    private const string BaseUrl = "https://www.postmodernissimo.com";
    private const string HomeUrl = BaseUrl + "/";

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestDelay;

    /// <summary>Creates the connector with the given transport, clock and pause between requests (one second when missing).</summary>
    public PostModernissimoConnector(HttpClient httpClient, TimeProvider? timeProvider = null, TimeSpan? requestDelay = null)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _requestDelay = requestDelay ?? WebsiteReader.DefaultDelay;
    }

    /// <inheritdoc />
    public string CinemaSlug => "postmodernissimo";

    /// <inheritdoc />
    public string CinemaName => "PostModernissimo";

    /// <inheritdoc />
    public async Task<ScrapeResult> ScrapeAsync(DateOnly today, IReadOnlyList<DateOnly>? dates, CancellationToken cancellationToken)
    {
        WebsiteReader site = new(_httpClient, _timeProvider, CinemaSlug, BaseUrl, _requestDelay);
        List<(string Slug, ScrapedFilm Film)> found;
        try
        {
            found = ReadHome(await site.ReadAsync(HomeUrl, cancellationToken).ConfigureAwait(false), dates);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new ScrapeResult { Errors = [site.NewError("scrape", ex, HomeUrl)] };
        }

        List<ScrapedFilm> films = [];
        List<ConnectorError> errors = [];
        bool refused = false;
        foreach ((string slug, ScrapedFilm film) in found)
        {
            ScrapedFilm complete = film;
            string? url = film.Showings[0].SourceUrl;
            if (!refused && site.IsOnTheSite(url))
            {
                try
                {
                    complete = CompleteFrom(await site.ReadAsync(url!, cancellationToken).ConfigureAwait(false), slug, url!, film);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    errors.Add(site.NewError("detail", ex, url!));
                    refused = WebsiteReader.IsRefusal(ex);
                }
            }

            films.Add(complete);
        }

        return new ScrapeResult { Films = FilmList.WithLinks(films, HomeUrl), Errors = errors };
    }

    private List<(string Slug, ScrapedFilm Film)> ReadHome(string homeHtml, IReadOnlyList<DateOnly>? dates)
    {
        IReadOnlyList<PayloadFilm> listed = PostModernissimoPayload.ReadFilms(homeHtml);
        Dictionary<string, string?> posters = ReadPosters(homeHtml);
        if (listed.Count == 0 && posters.Count > 0)
        {
            throw new InvalidOperationException("The home page lists films, but their showings cannot be read.");
        }

        List<(string Slug, ScrapedFilm Film)> films = [];
        foreach (PayloadFilm film in listed.Where(film => !EventWords().IsMatch(film.Title)))
        {
            string title = PostModernissimoPayload.Decode(film.Title);
            string key = TitleNormalizer.Normalize(title);
            string? url = LegacyUrlResolver.ResolveWeb(HomeUrl, film.Permalink);
            IReadOnlyList<ScrapedShowing> showings = FilmList.Showings(CinemaSlug, ReadStarts(film.Shows, dates), url);
            if (key.Length == 0 || showings.Count == 0)
            {
                continue;
            }

            string? director = PostModernissimoPayload.TextOf(film.Details, "regia")?.Trim().Trim('(', ')').Trim();
            films.Add((film.Slug, new ScrapedFilm
            {
                Title = title,
                TitleNormalized = key,
                Poster = posters.GetValueOrDefault(film.Slug) ?? ReadCover(film.Details),
                Description = film.Synopsis,
                Director = string.IsNullOrEmpty(director) ? null : director,
                Genres = [.. (PostModernissimoPayload.TextOf(film.Details, "genere") ?? string.Empty).Split([',', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
                DurationMinutes = DurationParser.ParseMinutes(PostModernissimoPayload.TextOf(film.Details, "durata")),
                Showings = showings,
            }));
        }

        return films;
    }

    private ScrapedFilm CompleteFrom(string pageHtml, string slug, string url, ScrapedFilm film)
    {
        // As in the Python code, only the days that the home page has are compared.
        DateOnly[] days = [.. film.Showings.Select(s => s.Date)];
        PayloadFilm? own = PostModernissimoPayload.ReadFilms(pageHtml).FirstOrDefault(f => string.Equals(f.Slug, slug, StringComparison.Ordinal));
        IReadOnlyList<ScrapedShowing> showings = own is null ? [] : FilmList.Showings(CinemaSlug, ReadStarts(own.Shows, days), url);
        return film with
        {
            Description = film.Description ?? PostModernissimoPayload.ReadSynopsisOf(pageHtml, slug) ?? ReadFirstParagraph(pageHtml),
            Showings = showings.Count > 0 ? showings : film.Showings,
        };
    }

    private static IEnumerable<(DateOnly Date, TimeOnly Time)> ReadStarts(IReadOnlyList<PayloadShow> shows, IReadOnlyList<DateOnly>? dates)
    {
        foreach (PayloadShow show in shows.Where(show => !show.IsOffProgramme))
        {
            if (DateOnly.TryParseExact(show.Date, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
                && (dates is null || dates.Count == 0 || dates.Contains(date))
                && FilmList.ReadTime(show.Time) is { } time)
            {
                yield return (date, time);
            }
        }
    }

    // The description in the head is cut by the website after about 100 characters, so it comes last.
    private static string? ReadFirstParagraph(string pageHtml)
    {
        using IDocument document = new HtmlParser().ParseDocument(pageHtml);
        string? paragraph = document.QuerySelector("article p, .film-content p, .description p") is { } element ? HtmlText.Of(element) : null;
        string? text = string.IsNullOrEmpty(paragraph) ? document.QuerySelector("meta[name='description']")?.GetAttribute("content")?.Trim() : paragraph;
        return string.IsNullOrEmpty(text) ? null : text;
    }

    // The posters by film: they are in the cards of the home page and not in its data.
    private static Dictionary<string, string?> ReadPosters(string homeHtml)
    {
        using IDocument document = new HtmlParser().ParseDocument(homeHtml);
        Dictionary<string, string?> posters = new(StringComparer.Ordinal);
        foreach (IElement card in document.QuerySelectorAll("ul.movie-container > li.movie-item"))
        {
            if (card.QuerySelector("a[href*='/films/']")?.GetAttribute("href") is { } link)
            {
                posters.TryAdd(link.TrimEnd('/').Split('/')[^1], LegacyUrlResolver.ResolveWeb(HomeUrl, WithoutProxy(card.QuerySelector("img")?.GetAttribute("src"))));
            }
        }

        return posters;
    }

    private static string? ReadCover(JsonElement details) =>
        details.ValueKind == JsonValueKind.Object && details.TryGetProperty("youtube_cover", out JsonElement cover)
            ? LegacyUrlResolver.ResolveWeb(HomeUrl, PostModernissimoPayload.TextOf(cover, "url"))
            : null;

    // "/_next/image?url=https%3A%2F%2F...&w=640" is the picture resized by the website: the original one is linked.
    private static string? WithoutProxy(string? address)
    {
        Match original = ProxiedImage().Match(address ?? string.Empty);
        return original.Success ? Uri.UnescapeDataString(original.Groups[1].Value.Replace('+', ' ')) : address;
    }

    [GeneratedRegex(@"/_next/image.*[?&]url=([^&]+)")]
    private static partial Regex ProxiedImage();

    // Original Python: any of these texts inside the title.
    [GeneratedRegex(@"\b(?:presentano|ospiti|rassegna|ospite|dal vivo|live|in concerto|concerto)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EventWords();
}
