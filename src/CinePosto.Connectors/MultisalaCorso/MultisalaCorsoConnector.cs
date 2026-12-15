using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Connectors.Pages;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;

namespace CinePosto.Connectors.MultisalaCorso;

/// <summary>
/// Connector of Multisala Corso, in Orvieto. Port of the connector of the Python project. The cinema is on the website of the
/// CineTuscia circuit: a page lists the films now showing, and the page of each film has a table with a row per day.
/// </summary>
/// <remarks>
/// <para>The <c>robots.txt</c> of the website asks for 10 seconds between requests, so that is the pause of a real run.</para>
/// <para>Deviations from the Python code: each address is asked once (no retry); only the pages of the same website are
/// asked; a relative address of a poster is completed; and when the website refuses the page of a film the run ends with
/// that error and no film, so that the stored showings are kept.</para>
/// </remarks>
public sealed partial class MultisalaCorsoConnector : ICinemaConnector
{
    /// <summary>The pause between two requests that the website asks for (<c>Crawl-delay: 10</c>).</summary>
    public static readonly TimeSpan CrawlDelay = TimeSpan.FromSeconds(10);

    private const string BaseUrl = "https://www.cinetusciavillage.it";
    private const string ListUrl = BaseUrl + "/mco";

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestDelay;

    /// <summary>Creates the connector with the given transport, clock and pause between requests (<see cref="CrawlDelay"/> when missing).</summary>
    public MultisalaCorsoConnector(HttpClient httpClient, TimeProvider? timeProvider = null, TimeSpan? requestDelay = null)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _requestDelay = requestDelay ?? CrawlDelay;
    }

    /// <inheritdoc />
    public string CinemaSlug => "multisala-corso";

    /// <inheritdoc />
    public string CinemaName => "Multisala Corso Orvieto";

    /// <inheritdoc />
    public async Task<ScrapeResult> ScrapeAsync(DateOnly today, IReadOnlyList<DateOnly>? dates, CancellationToken cancellationToken)
    {
        WebsiteReader site = new(_httpClient, _timeProvider, CinemaSlug, BaseUrl, _requestDelay);
        IReadOnlyList<(string Title, string Url)> listed;
        try
        {
            listed = ReadList(await site.ReadAsync(ListUrl, cancellationToken).ConfigureAwait(false), site);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new ScrapeResult { Errors = [site.NewError("scrape", ex, ListUrl)] };
        }

        List<ScrapedFilm> films = [];
        List<ConnectorError> errors = [];
        foreach ((string title, string url) in listed)
        {
            try
            {
                if (ReadFilm(await site.ReadAsync(url, cancellationToken).ConfigureAwait(false), url, title) is { } film)
                {
                    films.Add(film);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                errors.Add(site.NewError("detail", ex, url));
                if (WebsiteReader.IsRefusal(ex))
                {
                    return new ScrapeResult { Errors = errors };
                }
            }
        }

        return new ScrapeResult { Films = FilmList.KeepDays(films, dates), Errors = errors };
    }

    private static IReadOnlyList<(string Title, string Url)> ReadList(string listHtml, WebsiteReader site)
    {
        using IDocument document = new HtmlParser().ParseDocument(listHtml);
        return
        [
            .. document.QuerySelectorAll("div.view-filmday div.view-content > div.views-row")
                .Select(card => card.QuerySelector(".views-field-title a[href]"))
                .OfType<IElement>()
                .Select(link => (Title: HtmlText.Of(link), Url: LegacyUrlResolver.ResolveWeb(BaseUrl, link.GetAttribute("href"))))
                .Where(film => film.Title.Length > 0 && site.IsOnTheSite(film.Url))
                .Select(film => (film.Title, film.Url!))
                .DistinctBy(film => film.Item2, StringComparer.Ordinal),
        ];
    }

    private ScrapedFilm? ReadFilm(string pageHtml, string url, string listedTitle)
    {
        using IDocument document = new HtmlParser().ParseDocument(pageHtml);
        string title = document.QuerySelector("h1.page-title") is { } heading ? HtmlText.Of(heading) : string.Empty;
        title = title.Length > 0 ? title : listedTitle;
        string key = TitleNormalizer.Normalize(title);
        IReadOnlyList<ScrapedShowing> showings = FilmList.Showings(CinemaSlug, ReadStarts(document), url);
        if (key.Length == 0 || showings.Count == 0)
        {
            return null;
        }

        // The fields are named in Italian: they are found by their label, not by the classes of the theme.
        Dictionary<string, string> fields = new(StringComparer.Ordinal);
        foreach (IElement field in document.QuerySelectorAll(".view-display-id-pp_film_info h4"))
        {
            if (field.QuerySelector(".views-label") is { } label && field.QuerySelector(".field-content") is { } value)
            {
                fields[HtmlText.Of(label).ToLowerInvariant()] = HtmlText.Of(value);
            }
        }

        string? synopsis = document.QuerySelector(".views-field-body-1.sinossi .field-content") is { } body ? HtmlText.Of(body) : null;
        return new ScrapedFilm
        {
            Title = title,
            TitleNormalized = key,
            Poster = LegacyUrlResolver.ResolveWeb(url, document.QuerySelector("div.film-loc img[src]")?.GetAttribute("src")),
            Description = string.IsNullOrEmpty(synopsis) ? null : synopsis,
            Director = fields.GetValueOrDefault("regia") is { Length: > 0 } director ? director : null,
            Genres = [.. fields.GetValueOrDefault("genere", string.Empty).Split([',', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            DurationMinutes = DurationParser.ParseMinutes(fields.GetValueOrDefault("durata")),
            Showings = showings,
        };
    }

    // The day is in the attribute of its cell, as a complete date. A cell such as "CHIUSO" has no time.
    private static IEnumerable<(DateOnly Date, TimeOnly Time)> ReadStarts(IDocument document)
    {
        foreach (IElement row in document.QuerySelectorAll(".view-display-id-pp_film_prog table tr"))
        {
            string? day = row.QuerySelector("[property='dc:date'][content]")?.GetAttribute("content");
            if (row.QuerySelector(".views-field-field-orari") is not { } cell
                || day is not { Length: >= 10 }
                || !DateOnly.TryParseExact(day[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
            {
                continue;
            }

            foreach (Match time in Time().Matches(HtmlText.Of(cell)))
            {
                if (FilmList.ReadTime(time.Value) is { } start)
                {
                    yield return (date, start);
                }
            }
        }
    }

    // Original Python: re.compile(r"\b(\d{1,2})[.:](\d{2})\b")
    [GeneratedRegex(@"\b[0-9]{1,2}[.:][0-9]{2}\b")]
    private static partial Regex Time();
}
