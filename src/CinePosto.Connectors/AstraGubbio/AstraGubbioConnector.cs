using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Connectors.Pages;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;

namespace CinePosto.Connectors.AstraGubbio;

/// <summary>
/// Connector of Cinema Astra, in Gubbio. Port of the connector of the Python project. The home page has a tab for each day
/// of one week, from Monday to Sunday, and the films of each day with their start times: it is the only page asked.
/// </summary>
/// <remarks>
/// <para>
/// A tab says only the weekday and the day of the month ("Lun 23"), so the week is the one nearest to today whose Monday
/// has that number.
/// </para>
/// <para>
/// Deviations from the Python code: the page is asked once (no retry), and a Monday that no near month has is an error,
/// while Python takes the current week and gives the showings wrong dates.
/// </para>
/// </remarks>
public sealed partial class AstraGubbioConnector : ICinemaConnector
{
    private const string BaseUrl = "https://www.cinemaastra.com";
    private const string HomeUrl = BaseUrl + "/";

    private static readonly string[] Days = ["mon", "tue", "wed", "thu", "fri", "sat", "sun"];

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the connector with the given transport and clock.</summary>
    public AstraGubbioConnector(HttpClient httpClient, TimeProvider? timeProvider = null)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public string CinemaSlug => "cinema-astra-gubbio";

    /// <inheritdoc />
    public string CinemaName => "Cinema Astra Gubbio";

    /// <inheritdoc />
    public async Task<ScrapeResult> ScrapeAsync(DateOnly today, IReadOnlyList<DateOnly>? dates, CancellationToken cancellationToken)
    {
        WebsiteReader site = new(_httpClient, _timeProvider, CinemaSlug, BaseUrl, WebsiteReader.DefaultDelay);
        try
        {
            string page = await site.ReadAsync(HomeUrl, cancellationToken).ConfigureAwait(false);
            return new ScrapeResult { Films = FilmList.WithLinks(FilmList.KeepDays(ReadFilms(page, today), dates), HomeUrl) };
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new ScrapeResult { Errors = [site.NewError("scrape", ex, HomeUrl)] };
        }
    }

    private IReadOnlyList<ScrapedFilm> ReadFilms(string pageHtml, DateOnly today)
    {
        using IDocument document = new HtmlParser().ParseDocument(pageHtml);
        Dictionary<string, DateOnly> week = ReadWeek(document, today);
        return FilmList.Merge(document.QuerySelectorAll("div.fw-tabs.movies div.row.movie-tabs")
            .Select(card => ReadFilm(card, week))
            .OfType<ScrapedFilm>());
    }

    // The days that have a tab. Without a Monday the dates cannot be known, so there are none.
    private static Dictionary<string, DateOnly> ReadWeek(IDocument document, DateOnly today)
    {
        Dictionary<string, int> numbers = new(StringComparer.Ordinal);
        foreach (IElement tab in document.QuerySelectorAll(".fw-tabs.movies > ul > li > a[href^='#']"))
        {
            string day = tab.GetAttribute("href")!.TrimStart('#').ToLowerInvariant();
            Match number = DayNumber().Match(HtmlText.Of(tab));
            if (Days.Contains(day) && number.Success)
            {
                numbers[day] = int.Parse(number.ValueSpan, CultureInfo.InvariantCulture);
            }
        }

        if (!numbers.TryGetValue(Days[0], out int mondayNumber))
        {
            return [];
        }

        DateOnly monday = NearestMonday(mondayNumber, today);
        return Days.Index().Where(day => numbers.ContainsKey(day.Item))
            .ToDictionary(day => day.Item, day => monday.AddDays(day.Index), StringComparer.Ordinal);
    }

    private static DateOnly NearestMonday(int number, DateOnly today)
    {
        DateOnly month = new(today.Year, today.Month, 1);
        DateOnly[] candidates =
        [
            .. new[] { month.AddMonths(-1), month, month.AddMonths(1) }
                .Where(first => number >= 1 && number <= DateTime.DaysInMonth(first.Year, first.Month))
                .Select(first => first.AddDays(number - 1))
                .Where(day => day.DayOfWeek == DayOfWeek.Monday),
        ];
        return candidates.Length > 0
            ? candidates.MinBy(day => Math.Abs(day.DayNumber - today.DayNumber))
            : throw new InvalidOperationException($"No month near {today:yyyy-MM-dd} has a Monday {number}.");
    }

    private ScrapedFilm? ReadFilm(IElement card, Dictionary<string, DateOnly> week)
    {
        string title = TextOf(card, "h3");
        string key = TitleNormalizer.Normalize(title);
        string? filmUrl = LegacyUrlResolver.ResolveWeb(HomeUrl, card.QuerySelector("a[href*='/movies/']")?.GetAttribute("href"));
        IReadOnlyList<ScrapedShowing> showings = FilmList.Showings(CinemaSlug, ReadStarts(card, week), filmUrl);
        if (key.Length == 0 || showings.Count == 0)
        {
            return null;
        }

        Match duration = Minutes().Match(TextOf(card, ".running-time"));
        return new ScrapedFilm
        {
            Title = title,
            TitleNormalized = key,
            Poster = LegacyUrlResolver.ResolveWeb(HomeUrl, card.QuerySelector("img[src]")?.GetAttribute("src")),
            Description = card.QuerySelectorAll("p")
                .Where(paragraph => paragraph.QuerySelector("a.arrow-button") is null)
                .Select(HtmlText.Of)
                .FirstOrDefault(text => text.Length > 0),
            Genres = [.. TextOf(card, "span.title").Split([',', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            DurationMinutes = duration.Success ? DurationParser.ParseMinutes(duration.Value) : null,
            Showings = showings,
        };
    }

    private static string TextOf(IElement card, string selector) =>
        card.QuerySelector(selector) is { } element ? HtmlText.Of(element) : string.Empty;

    // The day is in the class of the item ("fri-time"), not in the tab that holds the card.
    private static IEnumerable<(DateOnly Date, TimeOnly Time)> ReadStarts(IElement card, Dictionary<string, DateOnly> week)
    {
        foreach (IElement item in card.QuerySelectorAll("ul.show-times li"))
        {
            Match? day = item.ClassList.Select(name => DayClass().Match(name)).FirstOrDefault(match => match.Success);
            if (day is null || !week.TryGetValue(day.Groups[1].Value.ToLowerInvariant(), out DateOnly date))
            {
                continue;
            }

            foreach (IElement span in item.QuerySelectorAll("span.time"))
            {
                if (FilmList.ReadTime(HtmlText.Of(span)) is { } time)
                {
                    yield return (date, time);
                }
            }
        }
    }

    // Original Python: _DAY_NUMBER_RE = re.compile(r"\b(\d{1,2})\b")
    [GeneratedRegex(@"\b[0-9]{1,2}\b")]
    private static partial Regex DayNumber();

    // Original Python: _TIME_CLASS_RE = re.compile(r"^(mon|tue|wed|thu|fri|sat|sun)-time$", re.IGNORECASE)
    [GeneratedRegex("^(mon|tue|wed|thu|fri|sat|sun)-time$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DayClass();

    // Original Python: _DURATION_RE = re.compile(r"(\d{1,3})\s*min", re.IGNORECASE)
    [GeneratedRegex(@"[0-9]{1,3}\s*min", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Minutes();
}
