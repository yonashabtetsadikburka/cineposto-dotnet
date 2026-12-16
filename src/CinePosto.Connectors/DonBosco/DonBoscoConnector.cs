using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Connectors.Pages;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;

namespace CinePosto.Connectors.DonBosco;

/// <summary>
/// Connector of Cinema Teatro Don Bosco, in Gualdo Tadino. Port of the connector of the Python project. The cinema
/// publishes no showtimes of its own: they are read from its page on CineMap, an aggregator, where each showing is a
/// schema.org <c>ScreeningEvent</c> in JSON-LD. Personal use only (requirements, section 9).
/// </summary>
/// <remarks>
/// <para>The page without a query has today; a page with <c>?date=</c> has the Monday-to-Sunday week of that day. The
/// first day of the run still missing in a week not asked yet is asked, at most three times. The poster, synopsis, director, genres and duration
/// come from the page of each film on CineMap.</para>
/// <para>Deviations from the Python code: each address is asked once, without retries, and only on the website of CineMap;
/// after a refusal (401, 403, 429) nothing else is asked: a refused programme page ends the run with that error and no
/// film, so that the stored showings are kept, and a refused film page ends the search for details with a "detail"
/// error.</para>
/// <para>Changed on purpose after parity: each week page is asked once, and a day without showings no longer stops the
/// search, so the later weeks of the run are still read. Python asked the same week again and stopped there.</para>
/// </remarks>
public sealed partial class DonBoscoConnector : ICinemaConnector
{
    private const string CinemaUrl = "https://www.cinemap.it/gualdo-tadino/cinema/don-bosco-gualdo-tadino";
    private const int MaxWeekPages = 3;

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestDelay;

    /// <summary>Creates the connector with the given transport, clock and pause between requests (one second when missing).</summary>
    public DonBoscoConnector(HttpClient httpClient, TimeProvider? timeProvider = null, TimeSpan? requestDelay = null)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _requestDelay = requestDelay ?? WebsiteReader.DefaultDelay;
    }

    /// <inheritdoc />
    public string CinemaSlug => "cinema-don-bosco";

    /// <inheritdoc />
    public string CinemaName => "Cinema Teatro Don Bosco";

    /// <inheritdoc />
    public async Task<ScrapeResult> ScrapeAsync(DateOnly today, IReadOnlyList<DateOnly>? dates, CancellationToken cancellationToken)
    {
        WebsiteReader site = new(_httpClient, _timeProvider, CinemaSlug, CinemaUrl, _requestDelay);
        IReadOnlyList<DateOnly> days = FilmList.DaysOf(today, dates);
        List<ConnectorError> errors = [];

        // A page that fails leaves out its days, as in Python: the others are still read.
        // Each week page is asked once: a day without showings stays missing, and the search goes on with the first
        // missing day of a week not asked yet. Python stopped at such a day and so never asked the later weeks.
        (List<JsonElement> events, bool refused) = await ReadEventsAsync(site, CinemaUrl, errors, cancellationToken).ConfigureAwait(false);
        HashSet<DateOnly> askedWeeks = [];
        for (int i = 0; i < MaxWeekPages && !refused; i++)
        {
            HashSet<DateOnly> covered = Covered(events);
            if (days.Where(day => !covered.Contains(day) && !askedWeeks.Contains(MondayOf(day))).Cast<DateOnly?>().FirstOrDefault() is not { } missing)
            {
                break;
            }

            askedWeeks.Add(MondayOf(missing));
            (List<JsonElement> week, refused) = await ReadEventsAsync(site, string.Create(CultureInfo.InvariantCulture, $"{CinemaUrl}?date={missing:yyyy-MM-dd}"), errors, cancellationToken).ConfigureAwait(false);
            if (week.Count == 0)
            {
                break;
            }

            events.AddRange(week);
        }

        if (refused)
        {
            return new ScrapeResult { Errors = errors };
        }

        List<ScrapedFilm> films = ReadFilms(events, days);
        await CompleteAsync(site, films, errors, cancellationToken).ConfigureAwait(false);
        return new ScrapeResult { Films = FilmList.WithLinks(films, CinemaUrl), Errors = errors };
    }

    // A page with ?date= has the Monday-to-Sunday week of that day.
    private static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private static async Task<(List<JsonElement> Events, bool Refused)> ReadEventsAsync(WebsiteReader site, string url, List<ConnectorError> errors, CancellationToken cancellationToken)
    {
        try
        {
            return ([.. Nodes(await site.ReadAsync(url, cancellationToken).ConfigureAwait(false)).Where(node => Text(node, "@type") == "ScreeningEvent")], false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            errors.Add(site.NewError("scrape", ex, url));
            return ([], WebsiteReader.IsRefusal(ex));
        }
    }

    // The days that the events read so far cover, also those out of the run.
    private static HashSet<DateOnly> Covered(IEnumerable<JsonElement> events) =>
        [.. events.Select(Start).OfType<DateTimeOffset>().Select(start => DateOnly.FromDateTime(start.DateTime))];

    // One showing for each event, with one time: the same film can start at the same minute in two languages.
    private List<ScrapedFilm> ReadFilms(IEnumerable<JsonElement> events, IReadOnlyList<DateOnly> days)
    {
        HashSet<DateOnly> window = [.. days];
        HashSet<(string, DateTime, TimeSpan, string)> seen = [];
        List<(string Title, List<ScrapedShowing> Showings)> films = [];
        foreach (JsonElement e in events)
        {
            string title = Name(e).Trim();
            if (title.Length == 0 || Start(e) is not { } start || !window.Contains(DateOnly.FromDateTime(start.DateTime)))
            {
                continue;
            }

            string? language = Language(e);
            if (!seen.Add((title, start.DateTime, start.Offset, language ?? string.Empty)))
            {
                continue;
            }

            if (films.FindIndex(film => film.Title == title) is var index && index < 0)
            {
                films.Add((title, []));
                index = films.Count - 1;
            }

            films[index].Showings.Add(new ScrapedShowing
            {
                CinemaSlug = CinemaSlug,
                Date = DateOnly.FromDateTime(start.DateTime),
                Times = [TimeOnly.FromDateTime(start.DateTime)],
                Language = language,
                SourceUrl = SourceUrl(e),
            });
        }

        return [.. films.Select(film => new ScrapedFilm { Title = film.Title, TitleNormalized = TitleNormalizer.Normalize(film.Title), Showings = film.Showings })];
    }

    // The details of a film are in its page on CineMap, once for each film page. They are an extra: a page that fails
    // is left out, as in Python, and a refusal ends the search.
    private static async Task CompleteAsync(WebsiteReader site, List<ScrapedFilm> films, List<ConnectorError> errors, CancellationToken cancellationToken)
    {
        Dictionary<string, ScrapedFilm> details = new(StringComparer.Ordinal);
        for (int i = 0; i < films.Count; i++)
        {
            string? url = SafeUrl(films[i].Showings[0].SourceUrl);
            if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out Uri? address)
                || !(address.Host == "cinemap.it" || address.Host.EndsWith(".cinemap.it", StringComparison.Ordinal))
                || address.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is not [.., var last])
            {
                continue;
            }

            string slug = last.ToLowerInvariant();
            if (!details.TryGetValue(slug, out ScrapedFilm? found))
            {
                if (!site.IsOnTheSite(url))
                {
                    continue;
                }

                try
                {
                    found = MovieDetails(await site.ReadAsync(url, cancellationToken).ConfigureAwait(false));
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    if (WebsiteReader.IsRefusal(ex))
                    {
                        errors.Add(site.NewError("detail", ex, url));
                        return;
                    }

                    continue;
                }

                // A page without a Movie is not kept: another film with the same page asks it again, as in Python.
                if (found is null)
                {
                    continue;
                }

                details[slug] = found;
            }

            ScrapedFilm film = films[i];
            films[i] = film with
            {
                Poster = film.Poster ?? found.Poster,
                Description = film.Description ?? found.Description,
                Genres = film.Genres.Count > 0 ? film.Genres : found.Genres,
                Director = film.Director ?? found.Director,
                DurationMinutes = film.DurationMinutes ?? found.DurationMinutes,
            };
        }
    }

    // The first Movie of the page, or null when it has none or has nothing about it.
    private static ScrapedFilm? MovieDetails(string html)
    {
        if (Nodes(html).FirstOrDefault(IsMovie) is not { ValueKind: JsonValueKind.Object } movie)
        {
            return null;
        }

        ScrapedFilm details = new()
        {
            Title = string.Empty,
            TitleNormalized = string.Empty,
            Poster = SafeUrl(ImageUrl(Property(movie, "image"))),
            Description = Text(movie, "description")?.Trim() is { Length: > 0 } description ? description : null,
            Director = PersonName(Property(movie, "director")),
            DurationMinutes = Property(movie, "duration") is { ValueKind: not JsonValueKind.Undefined and not JsonValueKind.Null } duration
                ? DurationParser.ParseMinutes(duration.ValueKind == JsonValueKind.String ? duration.GetString() : duration.GetRawText())
                : null,
            Genres = GenreNormalizer.Normalize(Property(movie, "genre")),
        };
        bool hasYear = new[] { "datePublished", "dateCreated" }.Select(name => Text(movie, name))
            .Any(date => date is { Length: >= 4 } && date[..4].All(char.IsAsciiDigit));
        return details.Poster is null && details.Description is null && details.Director is null && details.DurationMinutes is null && details.Genres.Count == 0 && !hasYear
            ? null
            : details;
    }

    private static bool IsMovie(JsonElement node)
    {
        JsonElement type = Property(node, "@type");
        IEnumerable<JsonElement> values = type.ValueKind == JsonValueKind.Array ? type.EnumerateArray() : [type];
        return values.Where(value => value.ValueKind == JsonValueKind.String && value.GetString()!.Length > 0)
            .Any(value => value.GetString()!.Split('/')[^1].Split(':')[^1] == "Movie");
    }

    // Python: the nodes of every JSON-LD block, walked as a stack (the last item of a list first), with @graph.
    private static List<JsonElement> Nodes(string html)
    {
        using IDocument document = new HtmlParser().ParseDocument(html);
        List<JsonElement> nodes = [];
        foreach (IElement script in document.QuerySelectorAll("script[type=\"application/ld+json\"]"))
        {
            if (string.IsNullOrWhiteSpace(script.TextContent))
            {
                continue;
            }

            JsonElement payload;
            try
            {
                payload = JsonSerializer.Deserialize<JsonElement>(script.TextContent);
            }
            catch (JsonException)
            {
                continue;
            }

            Stack<JsonElement> stack = new([payload]);
            while (stack.TryPop(out JsonElement node))
            {
                if (node.ValueKind == JsonValueKind.Object)
                {
                    if (node.TryGetProperty("@graph", out JsonElement graph) && graph.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in graph.EnumerateArray())
                        {
                            stack.Push(item);
                        }
                    }

                    nodes.Add(node);
                }
                else if (node.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in node.EnumerateArray())
                    {
                        stack.Push(item);
                    }
                }
            }
        }

        return nodes;
    }

    // CineMap writes the start in UTC ("Z"): without the conversion a film at 20:30 would be at 19:30.
    private static DateTimeOffset? Start(JsonElement e) => Text(e, "startDate") is { Length: > 0 } raw ? RomeTime.FromIso(raw) : null;

    // Python: str(event.get("name") or "").
    private static string Name(JsonElement e) => Property(e, "name") switch
    {
        { ValueKind: JsonValueKind.String } name => name.GetString()!,
        { ValueKind: JsonValueKind.Number } name when name.GetDouble() != 0 => name.GetRawText(),
        { ValueKind: JsonValueKind.True } => "True",
        _ => string.Empty,
    };

    // Italian is the silent default; English is the original version. Other codes are shown in capitals.
    private static string? Language(JsonElement e)
    {
        if (Text(e, "inLanguage")?.Trim() is not { Length: > 0 } code)
        {
            return null;
        }

        return code.ToLowerInvariant() switch
        {
            "it" => null,
            "en" or "vos" => "VERSIONE ORIGINALE",
            var other => other.ToUpperInvariant(),
        };
    }

    // The page of the film on CineMap, not the booking of the single showing: one link serves all its times.
    private static string? SourceUrl(JsonElement e) =>
        (Property(e, "workPresented") is { ValueKind: JsonValueKind.Object } work ? SafeUrl(Text(work, "@id")) : null)
        ?? (Property(e, "offers") is { ValueKind: JsonValueKind.Object } offers ? SafeUrl(Text(offers, "url")) : null);

    private static string? ImageUrl(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!.Trim() is { Length: > 0 } url ? url : null,
        JsonValueKind.Object => new[] { "url", "contentUrl" }.Select(name => Text(value, name)?.Trim()).FirstOrDefault(url => url is { Length: > 0 }),
        JsonValueKind.Array => value.EnumerateArray().Select(ImageUrl).FirstOrDefault(url => url is not null),
        _ => null,
    };

    private static string? PersonName(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!.Trim() is { Length: > 0 } name ? name : null,
        JsonValueKind.Object => Text(value, "name")?.Trim() is { Length: > 0 } name ? name : null,
        JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(PersonName).OfType<string>()) is { Length: > 0 } names ? names : null,
        _ => null,
    };

    // Python: only absolute http(s) addresses; JSON-LD is not trusted.
    private static string? SafeUrl(string? value) =>
        value is { Length: > 0 } && AbsoluteWeb().Match(value) is { Success: true } match
        && match.Groups[1].Value.ToLowerInvariant() is "http" or "https" && match.Groups[2].Value.Length > 0
            ? value
            : null;

    private static JsonElement Property(JsonElement node, string name) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out JsonElement value) ? value : default;

    private static string? Text(JsonElement node, string name) =>
        Property(node, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    [GeneratedRegex("^([A-Za-z][A-Za-z0-9+.-]*)://([^/?#]*)")]
    private static partial Regex AbsoluteWeb();
}
