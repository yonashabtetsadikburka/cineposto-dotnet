using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Domain.Models;

namespace CinePosto.Connectors.Pages;

/// <summary>Port of the synopsis rules of the Python project: which text is too weak, and where a better one is.</summary>
internal static partial class SynopsisReader
{
    /// <summary>A shorter text is a catchphrase of the home page or a cut description, not a synopsis.</summary>
    private const int MinimumLength = 150;

    /// <summary>True when the text is missing, short, cut with an ellipsis or only says who directed the film.</summary>
    public static bool IsWeak(string? text) =>
        string.IsNullOrWhiteSpace(text)
        || text.Trim().Length < MinimumLength
        || IsCut(text)
        || OneLiner().IsMatch(text.Trim());

    /// <summary>The first paragraph of the article of a film page, or else the description in its head.</summary>
    public static string? Read(string pageHtml)
    {
        using IDocument document = new HtmlParser().ParseDocument(pageHtml);
        string? paragraph = document.QuerySelectorAll("article p").Select(HtmlText.Of).FirstOrDefault(text => text.Length > 0);
        if (paragraph is not null)
        {
            return paragraph;
        }

        return new[] { "meta[property='og:description']", "meta[name='description']" }
            .Select(selector => document.QuerySelector(selector)?.GetAttribute("content")?.Trim())
            .FirstOrDefault(text => !string.IsNullOrEmpty(text));
    }

    /// <summary>
    /// Python: <c>fill_synopses_from_film_pages</c>. A list page often has only a catchphrase: the synopsis is in the page
    /// of the film, which is asked only when it is on the website of the cinema. It is an extra, so a failure is recorded,
    /// the showings are kept, and no other film page is asked (deviation: Python goes on).
    /// </summary>
    public static async Task CompleteAsync(WebsiteReader site, List<ScrapedFilm> films, List<ConnectorError> errors, CancellationToken cancellationToken)
    {
        for (int i = 0; i < films.Count; i++)
        {
            string? url = films[i].Showings[0].SourceUrl;
            if (!IsWeak(films[i].Description) || !site.IsOnTheSite(url))
            {
                continue;
            }

            try
            {
                string? synopsis = Read(await site.ReadAsync(url!, cancellationToken).ConfigureAwait(false));
                films[i] = films[i] with { Description = Fuller(synopsis, films[i].Description) };
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                errors.Add(site.NewError("detail", ex, url!));
                return;
            }
        }
    }

    /// <summary>The fuller of two texts: a whole one is better than a cut one, and then the longer one is better.</summary>
    public static string? Fuller(string? first, string? second)
    {
        if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second))
        {
            return string.IsNullOrEmpty(first) ? second : first;
        }

        if (IsCut(first) != IsCut(second))
        {
            return IsCut(first) ? second : first;
        }

        return first.Length >= second.Length ? first : second;
    }

    private static bool IsCut(string text) => CutEnd().IsMatch(text);

    // Original Python: _TRUNCATED_TAIL = re.compile(r"(\.{3}|…)\s*$")
    [GeneratedRegex(@"(\.{3}|…)\s*$")]
    private static partial Regex CutEnd();

    // Original Python: _ONE_LINER_RE = re.compile(r"^(?:film del \d{4}\b|film diretto da\b)", re.IGNORECASE)
    [GeneratedRegex(@"^(?:film del \d{4}\b|film diretto da\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OneLiner();
}
