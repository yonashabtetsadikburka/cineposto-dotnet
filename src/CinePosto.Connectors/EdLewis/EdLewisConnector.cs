using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Connectors.Pages;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;

namespace CinePosto.Connectors.EdLewis;

/// <summary>
/// Connector of Sala Cinema Ed Lewis, in Montone. Port of the connector of the Python project. The cinema has no website:
/// its films are events of the town council, whose page passes them as JSON to a component (<c>explore-info</c>). The
/// events that speak of "Ed Lewis" or of "cinema" are kept.
/// </summary>
/// <remarks>
/// <para>The council publishes its contents under CC BY 4.0: every showing links the page of its event.</para>
/// <para>The page has only the first events: the others are asked as JSON, at most <see cref="MaxPages"/> pages and
/// <see cref="MaxEvents"/> events. A later page that fails is left out, as in Python. Deviations from the Python code:
/// each address is asked once, without retries; a later page off the website of the council is not asked; and when the
/// website refuses a later page, the run ends with that error and no film, so that the stored showings are kept.</para>
/// <para>Changed on purpose after parity: the title of a film is the title of its event without the name of the hall
/// ("Sala Cinema ED LEWIS proiezione del film: ..."), with the "bold" letters of Unicode made plain (see
/// <see cref="FilmTitle"/>). Python keeps the whole title of the event.</para>
/// </remarks>
public sealed partial class EdLewisConnector : ICinemaConnector
{
    /// <summary>The most pages of events read in one run.</summary>
    public const int MaxPages = 5;

    /// <summary>The most events read in one run when the page has later pages.</summary>
    public const int MaxEvents = 30;

    private const string EventsUrl = "https://comune.montone.pg.it/eventi";

    private static readonly string[] Keywords = ["ed lewis", "cinema"];

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestDelay;

    /// <summary>Creates the connector with the given transport, clock and pause between requests (one second when missing).</summary>
    public EdLewisConnector(HttpClient httpClient, TimeProvider? timeProvider = null, TimeSpan? requestDelay = null)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _requestDelay = requestDelay ?? WebsiteReader.DefaultDelay;
    }

    /// <inheritdoc />
    public string CinemaSlug => "cinema-ed-lewis";

    /// <inheritdoc />
    public string CinemaName => "Sala Cinema Ed Lewis";

    /// <inheritdoc />
    public async Task<ScrapeResult> ScrapeAsync(DateOnly today, IReadOnlyList<DateOnly>? dates, CancellationToken cancellationToken)
    {
        WebsiteReader site = new(_httpClient, _timeProvider, CinemaSlug, EventsUrl, _requestDelay);
        string pageHtml;
        try
        {
            pageHtml = await site.ReadAsync(EventsUrl, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new ScrapeResult { Errors = [site.NewError("scrape", ex, EventsUrl)] };
        }

        List<JsonElement> events;
        string? loadUrl;
        try
        {
            (events, loadUrl) = ReadPage(pageHtml);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            return new ScrapeResult { Errors = [site.NewError("parse", ex, EventsUrl)] };
        }

        if (loadUrl is not null)
        {
            int pageSize = events.Count;
            List<JsonElement> collected = [.. events];
            for (int page = 2; page <= MaxPages && collected.Count < MaxEvents; page++)
            {
                string url = $"{loadUrl}{(loadUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?')}page={page}";
                List<JsonElement>? more = null;
                if (site.IsOnTheSite(url))
                {
                    try
                    {
                        more = PageEvents(await site.ReadAsync(url, "application/json", cancellationToken).ConfigureAwait(false));
                    }
                    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        if (WebsiteReader.IsRefusal(ex))
                        {
                            return new ScrapeResult { Errors = [site.NewError("scrape", ex, url)] };
                        }
                    }
                }

                if (more is null)
                {
                    break;
                }

                collected.AddRange(more);
                if (more.Count == 0 || more.Count < pageSize)
                {
                    break;
                }
            }

            events = [.. Dedupe(collected).Take(MaxEvents)];
        }
        else
        {
            events = Dedupe(events);
        }

        return new ScrapeResult { Films = FilmList.WithLinks(ReadFilms(events, FilmList.DaysOf(today, dates)), EventsUrl) };
    }

    private static (List<JsonElement> Events, string? LoadUrl) ReadPage(string pageHtml)
    {
        using IDocument document = new HtmlParser().ParseDocument(pageHtml);
        IElement node = document.QuerySelector("explore-info") ?? throw new InvalidDataException("The page has no explore-info element: the list of events has changed.");
        string raw = node.GetAttribute(":contents") is { Length: > 0 } contents ? contents : throw new InvalidDataException("The explore-info element has no :contents attribute.");
        JsonElement payload = JsonSerializer.Deserialize<JsonElement>(raw);
        if (payload.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException(":contents is not a list of events.");
        }

        string? loadUrl = node.GetAttribute("load-url");
        return ([.. payload.EnumerateArray()], string.IsNullOrWhiteSpace(loadUrl) ? null : loadUrl);
    }

    // A later page is {"data": [...]} or a bare list. Anything else leaves it out.
    private static List<JsonElement>? PageEvents(string json)
    {
        JsonElement payload;
        try
        {
            payload = JsonSerializer.Deserialize<JsonElement>(json);
        }
        catch (JsonException)
        {
            return null;
        }

        JsonElement data = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("data", out JsonElement inner) ? inner : payload;
        return data.ValueKind == JsonValueKind.Array ? [.. data.EnumerateArray()] : null;
    }

    // The first event of each id is kept. An event without an id is known by its address, title and start.
    private static List<JsonElement> Dedupe(IEnumerable<JsonElement> events)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        return [.. events.Where(e => Key(e) is not { } key || seen.Add(key))];
    }

    private static string? Key(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (e.TryGetProperty("id", out JsonElement id) && id.ValueKind != JsonValueKind.Null && PythonText(id).Trim().Length > 0)
        {
            return "id\n" + PythonText(id);
        }

        string link = Clean(Text(e, "permalink")) ?? Clean(Text(e, "share_url")) ?? string.Empty;
        string title = Clean(Text(e, "title")) ?? string.Empty;
        if (link.Length == 0 && title.Length == 0)
        {
            return null;
        }

        string start = e.TryGetProperty("infoable", out JsonElement info) && info.ValueKind == JsonValueKind.Object ? Text(info, "start_date")?.Trim() ?? string.Empty : string.Empty;
        return $"other\n{link}\n{title}\n{start}";
    }

    private List<ScrapedFilm> ReadFilms(IEnumerable<JsonElement> events, IReadOnlyList<DateOnly> days)
    {
        HashSet<DateOnly> wanted = [.. days];
        SortedDictionary<string, (string Title, SortedDictionary<DateOnly, (SortedSet<TimeOnly> Times, string? Url)> Days)> films = new(StringComparer.Ordinal);
        foreach (JsonElement e in events.Where(e => e.ValueKind == JsonValueKind.Object && MentionsTheCinema(e)))
        {
            string? title = FilmTitle(Clean(Text(e, "title")));
            if (title is null || LocalStart(e) is not { } start || !wanted.Contains(DateOnly.FromDateTime(start)))
            {
                continue;
            }

            string key = TitleNormalizer.Normalize(title);
            if (key.Length == 0)
            {
                continue;
            }

            if (!films.TryGetValue(key, out var film))
            {
                film = (title, []);
                films[key] = film;
            }

            DateOnly date = DateOnly.FromDateTime(start);
            if (!film.Days.TryGetValue(date, out var slot))
            {
                slot = ([], null);
            }

            if (HasTime(e, start))
            {
                slot.Times.Add(TimeOnly.FromDateTime(start));
            }

            film.Days[date] = (slot.Times, slot.Url ?? EventUrl(e));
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

    private static bool MentionsTheCinema(JsonElement e)
    {
        string text = string.Join(' ', new[] { "title", "abstract", "permalink", "share_url" }.Select(name => Text(e, name)).OfType<string>())
            .ToLowerInvariant().Replace('-', ' ');
        return Keywords.Any(keyword => text.Contains(keyword, StringComparison.Ordinal));
    }

    // The website stores the start in UTC ("Z"): without the conversion a film at 21:00 would be at 20:00.
    private static DateTime? LocalStart(JsonElement e)
    {
        if (!e.TryGetProperty("infoable", out JsonElement info) || info.ValueKind != JsonValueKind.Object || Text(info, "start_date") is not { } raw)
        {
            return null;
        }

        return RomeTime.FromIso(raw.Trim())?.DateTime;
    }

    // An event of the whole day, or one that starts at midnight, has a day and no time.
    private static bool HasTime(JsonElement e, DateTime start)
    {
        if (e.TryGetProperty("infoable", out JsonElement info) && info.ValueKind == JsonValueKind.Object
            && (info.TryGetProperty("all_day", out JsonElement allDay) ? PythonText(allDay) : "0") == "1")
        {
            return false;
        }

        return start.Hour != 0 || start.Minute != 0;
    }

    private static string? EventUrl(JsonElement e) => new[] { "share_url", "permalink" }.Select(name => Text(e, name))
        .FirstOrDefault(url => url is not null && (url.StartsWith("http://", StringComparison.Ordinal) || url.StartsWith("https://", StringComparison.Ordinal)));

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // Python: str(value) of a JSON value.
    private static string PythonText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.True => "True",
        JsonValueKind.False => "False",
        JsonValueKind.Null => "None",
        _ => value.GetRawText(),
    };

    /// <summary>
    /// The title of the film in the title of its event. The council writes the films as "Sala Cinema ED LEWIS proiezione
    /// del film: A Christmas Carol", often in the "bold" letters of Unicode (𝐀 𝐂𝐡𝐫𝐢𝐬𝐭𝐦𝐚𝐬): those become plain letters
    /// (NFKC), and what comes before the first colon goes when it names the hall or a projection. Any other title, such
    /// as "Nuovo Cinema Paradiso: versione restaurata", is kept whole.
    /// </summary>
    internal static string? FilmTitle(string? title)
    {
        if (title is null)
        {
            return null;
        }

        string text = Spaces().Replace(title.Normalize(NormalizationForm.FormKC), " ").Trim();
        int colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0 && HallOrProjection().IsMatch(text[..colon]))
        {
            string rest = text[(colon + 1)..].Trim().Trim(TitleQuotes).Trim();
            if (rest.Length > 0)
            {
                return rest;
            }
        }

        return text.Length > 0 ? text : null;
    }

    private static readonly char[] TitleQuotes = ['"', '“', '”', '«', '»', '\''];

    [GeneratedRegex(@"ed\s+lewis|proiezion", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HallOrProjection();

    private static string? Clean(string? text) =>
        text is null ? null : Spaces().Replace(WebUtility.HtmlDecode(text), " ").Trim() is { Length: > 0 } cleaned ? cleaned : null;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
