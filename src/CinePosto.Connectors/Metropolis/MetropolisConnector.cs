using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Connectors.Pages;
using CinePosto.Connectors.SchemaOrg;
using CinePosto.Domain.Models;

namespace CinePosto.Connectors.Metropolis;

/// <summary>
/// Connector of Cinema Metropolis, in Umbertide. Port of the connector of the Python project. The home page lists the
/// films now showing without their times, which are in the page of each film, marked up with schema.org.
/// </summary>
/// <remarks>
/// The sitemap of the website is never read: it holds some hundred films of past years. Deviations from the Python code:
/// each address is asked once (no retry), and a film found on two pages is completed with what the second one adds.
/// </remarks>
public sealed partial class MetropolisConnector : ICinemaConnector
{
    private const string BaseUrl = "https://www.cinemametropolis.it";
    private const string HomeUrl = BaseUrl + "/";

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestDelay;

    /// <summary>Creates the connector with the given transport, clock and pause between requests (one second when missing).</summary>
    public MetropolisConnector(HttpClient httpClient, TimeProvider? timeProvider = null, TimeSpan? requestDelay = null)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _requestDelay = requestDelay ?? WebsiteReader.DefaultDelay;
    }

    /// <inheritdoc />
    public string CinemaSlug => "cinema-metropolis";

    /// <inheritdoc />
    public string CinemaName => "Cinema Metropolis";

    /// <inheritdoc />
    public async Task<ScrapeResult> ScrapeAsync(DateOnly today, IReadOnlyList<DateOnly>? dates, CancellationToken cancellationToken)
    {
        WebsiteReader site = new(_httpClient, _timeProvider, CinemaSlug, BaseUrl, _requestDelay);
        IReadOnlyList<string> filmUrls;
        try
        {
            filmUrls = ReadFilmUrls(await site.ReadAsync(HomeUrl, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new ScrapeResult { Errors = [site.NewError("scrape", ex, HomeUrl)] };
        }

        List<ScrapedFilm> films = [];
        List<ConnectorError> errors = [];
        foreach (string url in filmUrls)
        {
            try
            {
                string page = await site.ReadAsync(url, cancellationToken).ConfigureAwait(false);
                films.AddRange(FilmList.WithLinks(SchemaOrgExtractor.Extract(page, url, CinemaSlug), url));
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                errors.Add(site.NewError("detail", ex, url));
            }
        }

        return new ScrapeResult { Films = FilmList.KeepDays(FilmList.Merge(films), dates), Errors = errors };
    }

    // The pages of the films that the home page names, each once: the schema.org addresses first, then the links.
    private static IReadOnlyList<string> ReadFilmUrls(string homeHtml)
    {
        using IDocument document = new HtmlParser().ParseDocument(homeHtml);
        IEnumerable<string?> addresses = document.QuerySelectorAll("[itemprop='url']")
            .Select(element => HtmlText.Attribute(element, "content") ?? HtmlText.Attribute(element, "href"))
            .Concat(document.QuerySelectorAll("a[href]").Select(link => HtmlText.Attribute(link, "href")));

        return
        [
            .. addresses.OfType<string>()
                .Select(address => FilmPage().Match(LegacyUrlResolver.Resolve(HomeUrl, address.Trim())))
                .Where(match => match.Success)
                .Select(match => match.Groups[1].Value)
                .DistinctBy(url => url.TrimEnd('/'), StringComparer.Ordinal),
        ];
    }

    // Only a film of this website, without its query: "/films/" alone is the list of all the films.
    [GeneratedRegex(@"^(https?://www\.cinemametropolis\.it/films/[^/?#]+/?)(?:[?#].*)?$", RegexOptions.Singleline)]
    private static partial Regex FilmPage();
}
