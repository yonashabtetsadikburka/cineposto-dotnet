using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Connectors.Pages;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;

namespace CinePosto.Connectors.AstraSanGiustino;

/// <summary>
/// Connector of Cinema Teatro Astra, in San Giustino. Port of the connector of the Python project. The programme page of
/// the website is a list of events grouped by day: an <c>h3</c> with the date (<c>16/12/2025</c>), then a block per event
/// with the title in <c>h4 &gt; a</c> and the time in a <c>dc:date</c> field.
/// </summary>
/// <remarks>
/// <para>The list is often empty: that is a week without showings. A page without the list, or with events that have no
/// title or date, is a "parse" error, so that a change of the website does not pass unseen.</para>
/// <para>Deviations from the Python code: the page is asked once, without retries, at the address it redirects to; and the
/// <c>robots.txt</c> of the website asks for 10 seconds between requests, which is the pause of a real run.</para>
/// </remarks>
public sealed partial class AstraSanGiustinoConnector : ICinemaConnector
{
    /// <summary>The pause between two requests that the website asks for (<c>Crawl-delay: 10</c>).</summary>
    public static readonly TimeSpan CrawlDelay = TimeSpan.FromSeconds(10);

    private const string BaseUrl = "https://www.astrazioni.net";

    // The address with the final slash, used by the Python project, answers with a redirect to this one.
    private const string ProgrammeUrl = BaseUrl + "/programmazione";

    private static readonly string[] TitleSelectors = ["h4 a", "h1 a, h2 a, h3 a, h5 a, h6 a", ".views-field-title a"];

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestDelay;

    /// <summary>Creates the connector with the given transport, clock and pause between requests (<see cref="CrawlDelay"/> when missing).</summary>
    public AstraSanGiustinoConnector(HttpClient httpClient, TimeProvider? timeProvider = null, TimeSpan? requestDelay = null)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _requestDelay = requestDelay ?? CrawlDelay;
    }

    /// <inheritdoc />
    public string CinemaSlug => "cinema-teatro-astra-san-giustino";

    /// <inheritdoc />
    public string CinemaName => "Cinema Teatro Astra";

    /// <inheritdoc />
    public async Task<ScrapeResult> ScrapeAsync(DateOnly today, IReadOnlyList<DateOnly>? dates, CancellationToken cancellationToken)
    {
        WebsiteReader site = new(_httpClient, _timeProvider, CinemaSlug, BaseUrl, _requestDelay);
        string pageHtml;
        try
        {
            pageHtml = await site.ReadAsync(ProgrammeUrl, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new ScrapeResult { Errors = [site.NewError("scrape", ex, ProgrammeUrl)] };
        }

        try
        {
            return new ScrapeResult { Films = FilmList.WithLinks(ReadFilms(pageHtml, FilmList.DaysOf(today, dates)), ProgrammeUrl) };
        }
        catch (InvalidDataException ex)
        {
            return new ScrapeResult { Errors = [site.NewError("parse", ex, ProgrammeUrl)] };
        }
    }

    private List<ScrapedFilm> ReadFilms(string pageHtml, IReadOnlyList<DateOnly> days)
    {
        using IDocument document = new HtmlParser().ParseDocument(pageHtml);
        IElement list = document.QuerySelector(".view-eventi-astra") ?? throw new InvalidDataException("The page has no .view-eventi-astra list.");
        DateOnly[] wanted = [.. days.Distinct().Order()];
        SortedDictionary<string, (string Title, SortedDictionary<DateOnly, (SortedSet<TimeOnly> Times, string? Url)> Days)> films = new(StringComparer.Ordinal);
        int blocks = 0;
        int readable = 0;
        IElement? heading = null;

        // The blocks are in a div next to the heading of their day: the list is read in order, keeping the last heading.
        foreach (IElement node in list.Descendants<IElement>().Where(e => e.LocalName is "h3" or "div"))
        {
            if (node.LocalName == "h3")
            {
                heading = node;
                continue;
            }

            if (!node.ClassList.Contains("views-field-nothing"))
            {
                continue;
            }

            blocks++;
            string? title = BlockTitle(node);
            List<(int Day, int Month, int? Year)> candidates = heading is null ? [] : DateCandidates(HtmlText.Of(heading));
            if (title is null || candidates.Count == 0)
            {
                continue;
            }

            readable++;
            DateOnly? date = wanted.Cast<DateOnly?>().FirstOrDefault(day => candidates.Any(c => c.Day == day!.Value.Day && c.Month == day.Value.Month && (c.Year is null || c.Year == day.Value.Year)));
            string key = TitleNormalizer.Normalize(title);
            if (date is null || key.Length == 0)
            {
                continue;
            }

            if (!films.TryGetValue(key, out var film))
            {
                film = (title, []);
                films[key] = film;
            }

            if (!film.Days.TryGetValue(date.Value, out var slot))
            {
                slot = ([], null);
            }

            slot.Times.UnionWith(BlockTimes(node));
            film.Days[date.Value] = (slot.Times, slot.Url ?? BlockUrl(node));
        }

        if (blocks > 0 && readable == 0)
        {
            throw new InvalidDataException($"{blocks} event blocks have no title or date that can be read.");
        }

        return
        [
            .. films.Select(film => new ScrapedFilm
            {
                Title = film.Value.Title,
                TitleNormalized = film.Key,
                Showings =
                [
                    .. film.Value.Days.Select(day => new ScrapedShowing
                    {
                        CinemaSlug = CinemaSlug,
                        Date = day.Key,
                        Times = [.. day.Value.Times],
                        SourceUrl = day.Value.Url,
                    }),
                ],
            }),
        ];
    }

    private static string? BlockTitle(IElement block) => TitleSelectors
        .SelectMany(selector => block.QuerySelectorAll(selector))
        .Select(element => Spaces().Replace(HtmlText.Of(element), " ").Trim())
        .FirstOrDefault(text => text.Length > 0);

    // The time of the dc:date field (its ISO value, or its text), else the times written in the block.
    private static IEnumerable<TimeOnly> BlockTimes(IElement block)
    {
        List<TimeOnly> times = [];
        foreach (IElement field in block.QuerySelectorAll("[property=\"dc:date\"]"))
        {
            Match match = IsoTime().Match(field.GetAttribute("content") ?? string.Empty);
            match = match.Success ? match : Time().Match(HtmlText.Of(field));
            if (match.Success)
            {
                times.Add(TimeOf(match));
            }
        }

        return times.Count > 0 ? times : Time().Matches(HtmlText.Of(block)).Select(TimeOf);
    }

    private static TimeOnly TimeOf(Match match) =>
        new(int.Parse(match.Groups["hour"].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups["minute"].Value, CultureInfo.InvariantCulture));

    // The link of the title first, then the first link of the block that stays on the website.
    private static string? BlockUrl(IElement block) => new[] { block.QuerySelector("h4 a[href]") }.Concat(block.QuerySelectorAll("a[href]"))
        .OfType<IElement>()
        .Select(anchor => LegacyUrlResolver.Resolve(BaseUrl + "/", anchor.GetAttribute("href")!.Trim()))
        .FirstOrDefault(url => Netloc(url) == "www.astrazioni.net");

    // Python: urlparse(url).netloc.
    private static string Netloc(string url) => NetlocPart().Match(url) is { Success: true } match ? match.Groups[1].Value : string.Empty;

    private static List<(int Day, int Month, int? Year)> DateCandidates(string text)
    {
        List<(int, int, int?)> candidates = [];
        foreach (Match match in NumericDate().Matches(text))
        {
            int day = int.Parse(match.Groups["day"].Value, CultureInfo.InvariantCulture);
            int month = int.Parse(match.Groups["month"].Value, CultureInfo.InvariantCulture);
            int? year = match.Groups["year"].Success ? int.Parse(match.Groups["year"].Value, CultureInfo.InvariantCulture) is var y && y < 100 ? y + 2000 : y : null;
            if (year is null or >= 1 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year ?? 2000, month))
            {
                candidates.Add((day, month, year));
            }
        }

        return candidates;
    }

    // Original Python: re.compile(r"\b(?P<day>\d{1,2})/(?P<month>\d{1,2})(?:/(?P<year>\d{2,4}))?\b")
    [GeneratedRegex(@"\b(?<day>[0-9]{1,2})/(?<month>[0-9]{1,2})(?:/(?<year>[0-9]{2,4}))?\b")]
    private static partial Regex NumericDate();

    // Original Python: re.compile(r"\b(?P<hour>[01]?\d|2[0-3])[:.](?P<minute>[0-5]\d)\b")
    [GeneratedRegex(@"\b(?<hour>[01]?[0-9]|2[0-3])[:.](?<minute>[0-5][0-9])\b")]
    private static partial Regex Time();

    // Original Python: re.compile(r"T(?P<hour>[01]\d|2[0-3]):(?P<minute>[0-5]\d)")
    [GeneratedRegex("T(?<hour>[01][0-9]|2[0-3]):(?<minute>[0-5][0-9])")]
    private static partial Regex IsoTime();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9+.-]*://([^/?#]*)")]
    private static partial Regex NetlocPart();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
