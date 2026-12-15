using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Connectors.Pages;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;

namespace CinePosto.Connectors.PoliteamaLucioli;

/// <summary>
/// Connector of Cityplex Politeama Lucioli, in Terni. Port of the connector of the Python project. A page lists the films
/// now showing, and the page of each film has its start times as text: "GIO 26/11/2026 20:45".
/// </summary>
/// <remarks>
/// Deviations from the Python code: each address is asked once (no retry), and when the website refuses the page of a film
/// the run ends with that error and no film, so that the stored showings are kept.
/// </remarks>
public sealed partial class PoliteamaLucioliConnector : ICinemaConnector
{
    private const string BaseUrl = "https://www.cinemapoliteamaterni.it";
    private const string ListUrl = BaseUrl + "/index.php";

    private static readonly char[] Quotes = ['"', '\'', '“', '”', '«', '»'];

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestDelay;

    /// <summary>Creates the connector with the given transport, clock and pause between requests (one second when missing).</summary>
    public PoliteamaLucioliConnector(HttpClient httpClient, TimeProvider? timeProvider = null, TimeSpan? requestDelay = null)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _requestDelay = requestDelay ?? WebsiteReader.DefaultDelay;
    }

    /// <inheritdoc />
    public string CinemaSlug => "politeama-lucioli";

    /// <inheritdoc />
    public string CinemaName => "Cityplex Politeama Lucioli";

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
            .. document.QuerySelectorAll("div.movie")
                .Select(card => card.QuerySelector("a.movie-title[href]"))
                .OfType<IElement>()
                .Select(link => (Title: Clean(link), Url: LegacyUrlResolver.ResolveWeb(ListUrl, link.GetAttribute("href"))))
                .Where(film => film.Title.Length > 0 && site.IsOnTheSite(film.Url))
                .Select(film => (film.Title, film.Url!))
                .DistinctBy(film => film.Item2, StringComparer.Ordinal),
        ];
    }

    private ScrapedFilm? ReadFilm(string pageHtml, string url, string listedTitle)
    {
        using IDocument document = new HtmlParser().ParseDocument(pageHtml);
        string title = Clean(document.QuerySelector(".movie_title"));
        title = title.Length > 0 ? title : listedTitle;
        string key = TitleNormalizer.Normalize(title);
        IReadOnlyList<ScrapedShowing> showings = FilmList.Showings(CinemaSlug, ReadStarts(document), url);
        if (key.Length == 0 || showings.Count == 0)
        {
            return null;
        }

        string description = Clean(document.QuerySelector(".movie_description"));
        return new ScrapedFilm
        {
            Title = title,
            TitleNormalized = key,
            Poster = LegacyUrlResolver.ResolveWeb(BaseUrl, document.QuerySelector("img.movie_image[src]")?.GetAttribute("src")),
            Description = description.Length == 0 ? null : description,
            Genres = [.. Clean(document.QuerySelector(".movie_category")).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            DurationMinutes = DurationParser.ParseMinutes(Clean(document.QuerySelector(".movie_duration"))),
            Showings = showings,
        };
    }

    // The weekday is only for the reader: the date is complete.
    private static IEnumerable<(DateOnly Date, TimeOnly Time)> ReadStarts(IDocument document)
    {
        foreach (IElement turn in document.QuerySelector(".turns_container")?.QuerySelectorAll(".turn") ?? Enumerable.Empty<IElement>())
        {
            Match start = Start().Match(HtmlText.Of(turn));
            if (start.Success
                && DateOnly.TryParseExact(start.Groups[1].Value, "d/M/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
                && FilmList.ReadTime(start.Groups[2].Value) is { } time)
            {
                yield return (date, time);
            }
        }
    }

    // One line, without double spaces and without the quotes around it.
    private static string Clean(IElement? element) =>
        element is null ? string.Empty : Spaces().Replace(HtmlText.Of(element).Trim(), " ").Trim(Quotes).Trim();

    // Original Python: re.compile(r"(\d{1,2})/(\d{1,2})/(\d{4})\s+(\d{1,2})[:.](\d{2})")
    [GeneratedRegex(@"([0-9]{1,2}/[0-9]{1,2}/[0-9]{4})\s+([0-9]{1,2}[:.][0-9]{2})")]
    private static partial Regex Start();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
