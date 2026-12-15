using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Connectors.Pages;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;

namespace CinePosto.Connectors.Monicelli;

/// <summary>
/// Connector of Cinema Mario Monicelli, in Narni. Port of the connector of the Python project. The home page has a card per
/// film: the title in an <c>h4</c>, and the days in an <c>h5</c> written as <c>LUN 23 ORE 17.00-19.00-21.00</c>.
/// </summary>
/// <remarks>
/// The page has neither the month nor the year: a line belongs to a day of the run when both the weekday and the day of the
/// month are the same. Deviation from the Python code: the page is asked once, without retries.
/// </remarks>
public sealed partial class MonicelliConnector : ICinemaConnector
{
    private const string HomeUrl = "https://www.cinemanarni.com/";

    private static readonly char[] Quotes = ['"', '\'', '“', '”', '«', '»'];

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestDelay;

    /// <summary>Creates the connector with the given transport, clock and pause between requests (one second when missing).</summary>
    public MonicelliConnector(HttpClient httpClient, TimeProvider? timeProvider = null, TimeSpan? requestDelay = null)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _requestDelay = requestDelay ?? WebsiteReader.DefaultDelay;
    }

    /// <inheritdoc />
    public string CinemaSlug => "cinema-monicelli";

    /// <inheritdoc />
    public string CinemaName => "Cinema Mario Monicelli";

    /// <inheritdoc />
    public async Task<ScrapeResult> ScrapeAsync(DateOnly today, IReadOnlyList<DateOnly>? dates, CancellationToken cancellationToken)
    {
        WebsiteReader site = new(_httpClient, _timeProvider, CinemaSlug, HomeUrl, _requestDelay);
        try
        {
            return new ScrapeResult { Films = ReadFilms(await site.ReadAsync(HomeUrl, cancellationToken).ConfigureAwait(false), FilmList.DaysOf(today, dates)) };
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new ScrapeResult { Errors = [site.NewError("scrape", ex, HomeUrl)] };
        }
    }

    private List<ScrapedFilm> ReadFilms(string homeHtml, IReadOnlyList<DateOnly> days)
    {
        ILookup<(DayOfWeek, int), DateOnly> byDay = days.ToLookup(day => (day.DayOfWeek, day.Day));
        using IDocument document = new HtmlParser().ParseDocument(homeHtml);
        List<ScrapedFilm> films = [];
        foreach (IElement card in document.QuerySelectorAll("li"))
        {
            if (card.QuerySelector("h4") is not { } heading || card.QuerySelector("h5") is not { } schedule)
            {
                continue;
            }

            string title = Spaces().Replace(HtmlText.Of(heading).Trim().Trim(Quotes).Trim(), " ");
            List<(DateOnly, TimeOnly)> starts = [.. ReadStarts(schedule, byDay)];
            if (title.Length == 0 || starts.Count == 0)
            {
                continue;
            }

            films.Add(new ScrapedFilm
            {
                Title = title,
                TitleNormalized = TitleNormalizer.Normalize(title),
                Poster = ReadPoster(card),
                // The card links the page of the film on another website, or nothing.
                Showings = FilmList.Showings(CinemaSlug, starts, schedule.QuerySelectorAll("a[href]").Select(a => LegacyUrlResolver.ResolveWeb(HomeUrl, a.GetAttribute("href"))).FirstOrDefault(url => url is not null) ?? HomeUrl),
            });
        }

        // The first card of a film counts, and the others add their start times and complete it.
        return [.. FilmList.MergeWithOneLink(films)];
    }

    private static IEnumerable<(DateOnly, TimeOnly)> ReadStarts(IElement schedule, ILookup<(DayOfWeek, int), DateOnly> byDay)
    {
        foreach (string line in HtmlText.Lines(schedule))
        {
            Match match = DayLine().Match(line.Trim());
            if (!match.Success)
            {
                continue;
            }

            (DayOfWeek, int) key = (FilmList.Weekday(match.Groups[1].Value), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
            foreach (Match time in TimeToken().Matches(match.Groups[3].Value))
            {
                if (FilmList.ReadTime(time.Value) is { } start)
                {
                    foreach (DateOnly day in byDay[key])
                    {
                        yield return (day, start);
                    }
                }
            }
        }
    }

    // The src is a thumbnail: the largest picture of the srcset is better.
    private static string? ReadPoster(IElement card)
    {
        if (card.QuerySelector("img") is not { } image)
        {
            return null;
        }

        string? largest = null;
        int width = -1;
        foreach (string[] parts in (image.GetAttribute("srcset") ?? string.Empty).Split(',').Select(c => c.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Where(p => p.Length > 0))
        {
            int candidate = parts.Length > 1 && parts[1].EndsWith('w') && int.TryParse(parts[1][..^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) ? w : 0;
            if (candidate > width)
            {
                (largest, width) = (parts[0], candidate);
            }
        }

        return LegacyUrlResolver.ResolveWeb(HomeUrl, largest ?? image.GetAttribute("src"));
    }

    // Original Python: re.compile(r"^(LUN|MAR|MER|GIO|VEN|SAB|DOM)\s+(\d{1,2})\s+ORE\s+(.+)$", re.IGNORECASE)
    [GeneratedRegex(@"^(LUN|MAR|MER|GIO|VEN|SAB|DOM)\s+([0-9]{1,2})\s+ORE\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DayLine();

    // Original Python: re.compile(r"(\d{1,2})[.:](\d{2})")
    [GeneratedRegex("[0-9]{1,2}[.:][0-9]{2}")]
    private static partial Regex TimeToken();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
