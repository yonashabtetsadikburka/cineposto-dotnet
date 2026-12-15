using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Connectors.Pages;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;

namespace CinePosto.Connectors.Pegasus;

/// <summary>
/// Connector of Cinéma Sala Pegasus, in Spoleto. Port of the connector of the Python project. The home page has a block per
/// film, with the title in an <c>h3</c> and lines such as <c>SAB. 28 NOVEMBRE - 18:30/21:15</c>. The synopsis is read from
/// the page of the film when the home page has none.
/// </summary>
/// <remarks>
/// The page has no year, and it still lists the days of the week before: a line belongs to a day of the run when the
/// weekday, the day and the month are the same. Deviations from the Python code: each page is asked once, without retries,
/// and the first film page that fails ends the search for synopses.
/// </remarks>
public sealed partial class PegasusConnector : ICinemaConnector
{
    private const string HomeUrl = "https://cinemasalapegasus.it/";

    private static readonly char[] Quotes = ['"', '\'', '“', '”', '«', '»'];

    // The website puts arrows and invisible characters before some lines.
    private static readonly char[] Noise = [' ', '\t', '\r', '\n', '→', '➜', '﻿', '​', '‌', '‍', ' '];

    private static readonly string[] Months =
        ["GENNAIO", "FEBBRAIO", "MARZO", "APRILE", "MAGGIO", "GIUGNO", "LUGLIO", "AGOSTO", "SETTEMBRE", "OTTOBRE", "NOVEMBRE", "DICEMBRE"];

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestDelay;

    /// <summary>Creates the connector with the given transport, clock and pause between requests (one second when missing).</summary>
    public PegasusConnector(HttpClient httpClient, TimeProvider? timeProvider = null, TimeSpan? requestDelay = null)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _requestDelay = requestDelay ?? WebsiteReader.DefaultDelay;
    }

    /// <inheritdoc />
    public string CinemaSlug => "cinema-sala-pegasus";

    /// <inheritdoc />
    public string CinemaName => "Cinéma Sala Pegasus";

    /// <inheritdoc />
    public async Task<ScrapeResult> ScrapeAsync(DateOnly today, IReadOnlyList<DateOnly>? dates, CancellationToken cancellationToken)
    {
        WebsiteReader site = new(_httpClient, _timeProvider, CinemaSlug, HomeUrl, _requestDelay);
        List<ScrapedFilm> films;
        try
        {
            films = ReadFilms(await site.ReadAsync(HomeUrl, cancellationToken).ConfigureAwait(false), FilmList.DaysOf(today, dates));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new ScrapeResult { Errors = [site.NewError("scrape", ex, HomeUrl)] };
        }

        List<ConnectorError> errors = [];
        await SynopsisReader.CompleteAsync(site, films, errors, cancellationToken).ConfigureAwait(false);
        return new ScrapeResult { Films = FilmList.WithLinks(films, HomeUrl), Errors = errors };
    }

    private List<ScrapedFilm> ReadFilms(string homeHtml, IReadOnlyList<DateOnly> days)
    {
        ILookup<(DayOfWeek, int, int), DateOnly> byDay = days.ToLookup(day => (day.DayOfWeek, day.Day, day.Month));
        using IDocument document = new HtmlParser().ParseDocument(homeHtml);
        List<ScrapedFilm> films = [];
        foreach (IElement block in document.QuerySelectorAll("div.wpb_text_column"))
        {
            if (block.QuerySelector("h3") is not { } heading)
            {
                continue;
            }

            string title = CleanTitle(HtmlText.Of(heading));
            List<(DateOnly, TimeOnly)> starts = [.. ReadStarts(HtmlText.Lines(block), byDay)];
            if (title.Length == 0 || starts.Count == 0)
            {
                continue;
            }

            // The link and the picture of the film are in the row of the page that holds the block.
            IElement? row = block.Ancestors<IElement>().FirstOrDefault(e => e.ClassList.Contains("inner_row")) ?? block.ParentElement;
            films.Add(new ScrapedFilm
            {
                Title = title,
                TitleNormalized = TitleNormalizer.Normalize(title),
                Poster = LegacyUrlResolver.ResolveWeb(HomeUrl, row?.QuerySelector("img[src]")?.GetAttribute("src")),
                Showings = FilmList.Showings(CinemaSlug, starts, LegacyUrlResolver.ResolveWeb(HomeUrl, row?.QuerySelector("a.column-link[href]")?.GetAttribute("href"))),
            });
        }

        return [.. FilmList.MergeWithOneLink(films)];
    }

    // A line can stop before its times: the next line completes it when it starts with a time.
    private static IEnumerable<(DateOnly, TimeOnly)> ReadStarts(IReadOnlyList<string> text, ILookup<(DayOfWeek, int, int), DateOnly> byDay)
    {
        string[] lines = [.. text.Select(line => line.Trim(Noise))];
        for (int i = 0; i < lines.Length; i++)
        {
            Match match = DayLine().Match(lines[i]);
            int month = Array.IndexOf(Months, match.Groups[3].Value.ToUpperInvariant()) + 1;
            if (!match.Success || month == 0)
            {
                continue;
            }

            string times = match.Groups[4].Value;
            if (!Time().IsMatch(times) && i + 1 < lines.Length && Continuation().IsMatch(lines[i + 1]))
            {
                times = $"{times} {lines[i + 1]}";
            }

            (DayOfWeek, int, int) key = (FilmList.Weekday(match.Groups[1].Value), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), month);
            foreach (Match time in Time().Matches(times))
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

    // "Tommaso Landucci presenta “I figli della scimmia”": the title is the part in quotes. "L’ essere amato" loses the
    // space after the apostrophe, so that it is the same film as in the other cinemas.
    private static string CleanTitle(string text)
    {
        string cleaned = Spaces().Replace(text.Trim(), " ");
        Match quoted = QuotedTitle().Match(cleaned);
        cleaned = quoted.Success ? quoted.Groups[1].Value.Trim() : cleaned.Trim(Quotes).Trim();
        return SpaceAfterApostrophe().Replace(cleaned, "$1");
    }

    // Original Python: re.compile(r"^\s*(LUN|MAR|MER|GIO|VEN|SAB|DOM)\.?\s+(\d{1,2})\s+([A-Za-zÀ-ÿ]+)\s*[-–]\s*(.*)$", re.IGNORECASE)
    [GeneratedRegex(@"^\s*(LUN|MAR|MER|GIO|VEN|SAB|DOM)\.?\s+([0-9]{1,2})\s+([A-Za-zÀ-ÿ]+)\s*[-–]\s*(.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DayLine();

    // Original Python: re.compile(r"\b(\d{1,2})[.:](\d{2})\b")
    [GeneratedRegex(@"\b[0-9]{1,2}[.:][0-9]{2}\b")]
    private static partial Regex Time();

    // Original Python: re.compile(r"^\s*\d{1,2}[:.]\d{2}\b")
    [GeneratedRegex(@"^\s*[0-9]{1,2}[:.][0-9]{2}\b")]
    private static partial Regex Continuation();

    // Original Python: re.compile(r"[“\"]([^”\"]+)[”\"]")
    [GeneratedRegex("[“\"]([^”\"]+)[”\"]")]
    private static partial Regex QuotedTitle();

    [GeneratedRegex(@"(['’])\s+")]
    private static partial Regex SpaceAfterApostrophe();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
