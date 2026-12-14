using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Connectors.Pages;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;

namespace CinePosto.Connectors.SalaFrau;

/// <summary>
/// Connector of Cinema Sala Frau, in Spoleto. Port of the connector of the Python project. A page lists the films now
/// showing, and the page of each film has its times as plain text: "SABATO 28 NOV ore 16.30/18.30/21.00".
/// </summary>
/// <remarks>
/// The text has no year: it is the one that puts the day nearest to today. Deviations from the Python code: each address
/// is asked once (no retry), and a paragraph with the times is never taken as the synopsis.
/// </remarks>
public sealed partial class SalaFrauConnector : ICinemaConnector
{
    // Without "www": the certificate of the website does not cover it.
    private const string BaseUrl = "https://cinemasalafrau.it";
    private const string ListUrl = BaseUrl + "/category/in-programmazione/";

    // Farther than this, a day is more likely of another year.
    private const int YearWindowDays = 180;

    private static readonly string[] Months = ["GEN", "FEB", "MAR", "APR", "MAG", "GIU", "LUG", "AGO", "SET", "OTT", "NOV", "DIC"];

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestDelay;

    /// <summary>Creates the connector with the given transport, clock and pause between requests (one second when missing).</summary>
    public SalaFrauConnector(HttpClient httpClient, TimeProvider? timeProvider = null, TimeSpan? requestDelay = null)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _requestDelay = requestDelay ?? WebsiteReader.DefaultDelay;
    }

    /// <inheritdoc />
    public string CinemaSlug => "cinema-sala-frau";

    /// <inheritdoc />
    public string CinemaName => "Cinema Sala Frau";

    /// <inheritdoc />
    public async Task<ScrapeResult> ScrapeAsync(DateOnly today, IReadOnlyList<DateOnly>? dates, CancellationToken cancellationToken)
    {
        WebsiteReader site = new(_httpClient, _timeProvider, CinemaSlug, BaseUrl, _requestDelay);
        IReadOnlyList<string> filmUrls;
        try
        {
            filmUrls = ReadFilmUrls(await site.ReadAsync(ListUrl, cancellationToken).ConfigureAwait(false), site);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new ScrapeResult { Errors = [site.NewError("scrape", ex, ListUrl)] };
        }

        List<ScrapedFilm> films = [];
        List<ConnectorError> errors = [];
        foreach (string url in filmUrls)
        {
            try
            {
                if (ReadFilm(await site.ReadAsync(url, cancellationToken).ConfigureAwait(false), url, today) is { } film)
                {
                    films.Add(film);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                errors.Add(site.NewError("detail", ex, url));
            }
        }

        return new ScrapeResult { Films = FilmList.KeepDays(FilmList.Merge(films), dates), Errors = errors };
    }

    private static IReadOnlyList<string> ReadFilmUrls(string listHtml, WebsiteReader site)
    {
        using IDocument document = new HtmlParser().ParseDocument(listHtml);
        return
        [
            .. document.QuerySelectorAll("article .title a[href]")
                .Select(link => LegacyUrlResolver.ResolveWeb(BaseUrl + "/", link.GetAttribute("href")))
                .OfType<string>()
                .Where(site.IsOnTheSite)
                .DistinctBy(url => url.TrimEnd('/'), StringComparer.Ordinal),
        ];
    }

    private ScrapedFilm? ReadFilm(string pageHtml, string url, DateOnly today)
    {
        using IDocument document = new HtmlParser().ParseDocument(pageHtml);
        if (document.QuerySelector("article") is not { } article)
        {
            return null;
        }

        string title = ReadTitle(document);
        string key = TitleNormalizer.Normalize(title);
        IReadOnlyList<ScrapedShowing> showings = FilmList.Showings(CinemaSlug, ReadStarts(HtmlText.Of(article), today), url);
        if (key.Length == 0 || showings.Count == 0)
        {
            return null;
        }

        return new ScrapedFilm
        {
            Title = title,
            TitleNormalized = key,
            Poster = LegacyUrlResolver.ResolveWeb(url, article.QuerySelector("img[src]")?.GetAttribute("src")),
            Description = article.QuerySelectorAll("p").Select(HtmlText.Of).FirstOrDefault(text => text.Length > 0 && !Schedule().IsMatch(text)),
            Showings = showings,
        };
    }

    private static string ReadTitle(IDocument document)
    {
        string heading = document.QuerySelector("h1") is { } h1 ? HtmlText.Of(h1) : string.Empty;
        return heading.Length > 0 ? heading : (document.Title ?? string.Empty).Split(" - Cinema")[0].Trim();
    }

    private static IEnumerable<(DateOnly Date, TimeOnly Time)> ReadStarts(string text, DateOnly today)
    {
        foreach (Match line in Schedule().Matches(text))
        {
            int day = int.Parse(line.Groups[1].ValueSpan, CultureInfo.InvariantCulture);
            int month = Array.IndexOf(Months, line.Groups[2].Value.ToUpperInvariant()) + 1;
            if (ResolveDate(day, month, today) is not { } date)
            {
                continue;
            }

            foreach (string part in line.Groups[3].Value.Split('/'))
            {
                if (FilmList.ReadTime(part) is { } time)
                {
                    yield return (date, time);
                }
            }
        }
    }

    // The year that puts the day near today, or else this year. A day that does not exist gives null.
    private static DateOnly? ResolveDate(int day, int month, DateOnly today)
    {
        DateOnly? thisYear = null;
        foreach (int year in new[] { today.Year, today.Year - 1, today.Year + 1 })
        {
            if (day < 1 || day > DateTime.DaysInMonth(year, month))
            {
                continue;
            }

            DateOnly date = new(year, month, day);
            if (Math.Abs(date.DayNumber - today.DayNumber) <= YearWindowDays)
            {
                return date;
            }

            thisYear ??= year == today.Year ? date : null;
        }

        return thisYear;
    }

    // Original Python, with re.IGNORECASE and the weekday in a group of its own:
    // (LUNED\S*|...|DOMENICA)\s+(\d{1,2})\s+(GEN|...|DIC)\w*\s*(?:ORE\s*)?(\d{1,2}[.:]\d{2}(?:\s*/\s*\d{1,2}[.:]\d{2})*)
    [GeneratedRegex(
        @"(?:LUNED\S*|MARTED\S*|MERCOLED\S*|GIOVED\S*|VENERD\S*|SABATO|DOMENICA)\s+([0-9]{1,2})\s+(GEN|FEB|MAR|APR|MAG|GIU|LUG|AGO|SET|OTT|NOV|DIC)\w*\s*(?:ORE\s*)?([0-9]{1,2}[.:][0-9]{2}(?:\s*/\s*[0-9]{1,2}[.:][0-9]{2})*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Schedule();
}
