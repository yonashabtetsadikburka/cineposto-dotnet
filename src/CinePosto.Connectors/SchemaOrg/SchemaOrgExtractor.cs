using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CinePosto.Connectors.TheSpace;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;
using static CinePosto.Connectors.LegacyJson;

namespace CinePosto.Connectors.SchemaOrg;

/// <summary>
/// Reads the films and the showtimes that a page marks up with schema.org. Port of the extractor of the Python project.
/// </summary>
/// <remarks>
/// <para>
/// Three forms are read: JSON-LD, where an event names its film by address; microdata with the film inside the event; and
/// microdata with the event inside the film. JSON-LD wins when it has at least one event.
/// </para>
/// <para>
/// There is no request and no filter by day here. Deviations from the Python code: a start without a time of day is
/// skipped (Python makes it midnight), and only http and https addresses are kept.
/// </para>
/// </remarks>
internal static partial class SchemaOrgExtractor
{
    private const string EventType = "ScreeningEvent";

    /// <summary>The films of a page in the order in which they appear, with their showings by day.</summary>
    public static IReadOnlyList<ScrapedFilm> Extract(string pageHtml, string baseUrl, string cinemaSlug)
    {
        using IDocument document = new HtmlParser().ParseDocument(pageHtml);
        FilmCollector films = new();

        List<JsonElement> graph = ReadGraph(document);
        List<JsonElement> events = [.. graph.Where(item => IsOfType(item, EventType))];
        if (events.Count > 0)
        {
            CollectJsonLd(graph, events, baseUrl, films);
        }
        else
        {
            foreach (IElement item in document.QuerySelectorAll("[itemtype]").Where(e => IsOfType(e, EventType)))
            {
                films.Add(ReadEvent(item, baseUrl), FirstValue(item, "startDate"));
            }
        }

        return films.Build(cinemaSlug);
    }

    // --- JSON-LD ---

    private static void CollectJsonLd(List<JsonElement> graph, List<JsonElement> events, string baseUrl, FilmCollector films)
    {
        Dictionary<string, JsonElement> movies = new(StringComparer.Ordinal);
        foreach (JsonElement item in graph.Where(item => IsOfType(item, "Movie")))
        {
            if (Property(item, "@id") is { ValueKind: JsonValueKind.String } id)
            {
                movies[id.GetString()!] = item;
            }
        }

        foreach (JsonElement item in events)
        {
            films.Add(ReadEvent(item, movies, baseUrl), Text(Property(item, "startDate")));
        }
    }

    // The items of every JSON-LD script that has at least one event. A script that is not valid JSON is skipped.
    private static List<JsonElement> ReadGraph(IDocument document)
    {
        List<JsonElement> graph = [];
        foreach (IElement script in document.QuerySelectorAll("script[type='application/ld+json']"))
        {
            JsonElement root;
            try
            {
                using JsonDocument json = JsonDocument.Parse(script.TextContent);
                root = json.RootElement.Clone();
            }
            catch (JsonException)
            {
                continue;
            }

            if (root.ValueKind == JsonValueKind.Object && Property(root, "@graph") is { ValueKind: JsonValueKind.Array } nested)
            {
                root = nested;
            }

            List<JsonElement> items = root.ValueKind switch
            {
                JsonValueKind.Array => [.. root.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object)],
                JsonValueKind.Object => [root],
                _ => [],
            };
            if (items.Any(item => IsOfType(item, EventType)))
            {
                graph.AddRange(items);
            }
        }

        return graph;
    }

    private static bool IsOfType(JsonElement item, string type)
    {
        JsonElement value = Property(item, "@type");
        return value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Any(v => IsText(v, type))
            : IsText(value, type);
    }

    private static bool IsText(JsonElement value, string text) =>
        value.ValueKind == JsonValueKind.String && string.Equals(value.GetString(), text, StringComparison.Ordinal);

    private static FilmData ReadEvent(JsonElement item, Dictionary<string, JsonElement> movies, string baseUrl)
    {
        FilmData film = new();
        JsonElement work = Property(item, "workPresented");
        if (work.ValueKind == JsonValueKind.Object)
        {
            string? id = Property(work, "@id") is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
            film = ReadMovie(id is not null && movies.TryGetValue(id, out JsonElement listed) ? listed : work, baseUrl);
        }
        else
        {
            film = film with { Title = Text(work) };
        }

        // Some sites write the synopsis on the event instead of the film.
        return film.CompletedWith(new FilmData { Title = Text(Property(item, "name")), Description = Text(Property(item, "description")) });
    }

    private static FilmData ReadMovie(JsonElement movie, string baseUrl) => new()
    {
        Title = Text(Property(movie, "name")),
        SourceUrl = Absolute(Text(IsTruthy(Property(movie, "@id")) ? Property(movie, "@id") : Property(movie, "url")), baseUrl),
        Poster = Absolute(Text(Property(movie, "image")), baseUrl),
        Description = Text(Property(movie, "description")),
        Director = Text(Property(movie, "director")),
        Duration = Text(Property(movie, "duration")),
        Genres = GenreNormalizer.Normalize(Property(movie, "genre")),
    };

    // A value can be a text, a list (its first item counts) or an object with a name or an address.
    private static string? Text(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                string text = value.GetString()!.Trim();
                return text.Length == 0 ? null : WebUtility.HtmlDecode(text);
            case JsonValueKind.Number:
                return value.GetRawText();
            case JsonValueKind.Array:
                return value.GetArrayLength() == 0 ? null : Text(value[0]);
            case JsonValueKind.Object:
                return Text(IsTruthy(Property(value, "name")) ? Property(value, "name") : Property(value, "url"));
            default:
                return null;
        }
    }

    // --- Microdata ---

    private static FilmData ReadEvent(IElement item, string baseUrl)
    {
        FilmData film = new();
        IElement? work = Values(item, "workPresented").FirstOrDefault();
        if (work is not null)
        {
            film = work.HasAttribute("itemscope") && IsOfType(work, "Movie")
                ? ReadMovie(work, baseUrl)
                : new FilmData { Title = ValueOf(work) };
        }

        // The card around the event completes the film, but it never gives the title: a site can put the event of a film
        // inside the card of another one.
        string? title = FirstValue(item, "name") ?? film.Title;
        IElement? card = item.ParentElement;
        while (card is not null && !IsOfType(card, "Movie"))
        {
            card = card.ParentElement;
        }

        if (card is not null)
        {
            film = film.CompletedWith(ReadMovie(card, baseUrl));
        }

        return film with { Title = title };
    }

    private static FilmData ReadMovie(IElement movie, string baseUrl) => new()
    {
        Title = FirstValue(movie, "name"),
        SourceUrl = Absolute(FirstValue(movie, "url"), baseUrl),
        Poster = Absolute(FirstValue(movie, "image"), baseUrl),
        Description = FirstValue(movie, "description"),
        Director = FirstValue(movie, "director"),
        Duration = FirstValue(movie, "duration"),
        Genres = [.. Values(movie, "genre").Select(ValueOf).OfType<string>()],
    };

    private static bool IsOfType(IElement element, string type) =>
        (element.GetAttribute("itemtype") ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Any(value => string.Equals(value.TrimEnd('/').Split('/')[^1], type, StringComparison.Ordinal));

    // The elements that hold a property of this item, leaving out those that belong to an item inside it.
    private static IEnumerable<IElement> Values(IElement item, string property) =>
        item.QuerySelectorAll("[itemprop]").Where(element =>
            element.GetAttribute("itemprop")!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains(property, StringComparer.Ordinal)
            && ReferenceEquals(OwnerOf(element, item), item));

    private static IElement OwnerOf(IElement element, IElement item)
    {
        IElement owner = element.ParentElement!;
        while (!ReferenceEquals(owner, item) && !owner.HasAttribute("itemscope"))
        {
            owner = owner.ParentElement!;
        }

        return owner;
    }

    private static string? FirstValue(IElement item, string property) =>
        Values(item, property).FirstOrDefault() is { } element ? ValueOf(element) : null;

    // "content" comes first on every element: some sites write it on a div, which the standard does not foresee.
    private static string? ValueOf(IElement element)
    {
        string? value = HtmlText.Attribute(element, "content") ?? element.LocalName switch
        {
            "a" or "area" or "link" => HtmlText.Attribute(element, "href"),
            "img" or "audio" or "video" or "embed" or "iframe" or "source" or "track" => HtmlText.Attribute(element, "src"),
            "time" => HtmlText.Attribute(element, "datetime") ?? HtmlText.Of(element),
            "data" => HtmlText.Attribute(element, "value"),
            _ => HtmlText.Of(element),
        };
        return string.IsNullOrEmpty(value) ? null : WebUtility.HtmlDecode(value);
    }

    // --- Values ---

    private static string? Absolute(string? url, string baseUrl)
    {
        if (url is null)
        {
            return null;
        }

        string absolute = LegacyUrlResolver.Resolve(baseUrl, url.Trim());
        return absolute.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || absolute.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? absolute
            : null;
    }

    // The day and the time as written: the sites write the local time, and an offset is not applied.
    private static bool TryReadStart(string? text, out DateOnly date, out TimeOnly time)
    {
        date = default;
        time = default;
        string value = text?.Trim() ?? string.Empty;
        value = value.EndsWith('Z') ? value[..^1] + "+00:00" : value;
        return value.Length > "yyyy-MM-dd".Length && TheSpaceDateTime.TryParse(value, out date, out time);
    }

    private static int? ReadMinutes(string? duration)
    {
        if (duration is null || !duration.StartsWith("PT", StringComparison.OrdinalIgnoreCase))
        {
            return DurationParser.ParseMinutes(duration);
        }

        Match match = IsoDuration().Match(duration);
        int total = (Number(match.Groups[1]) * 60) + Number(match.Groups[2]) + (Number(match.Groups[3]) >= 30 ? 1 : 0);
        return total > 0 ? total : null;
    }

    private static int Number(Group group) => group.Success ? int.Parse(group.ValueSpan, CultureInfo.InvariantCulture) : 0;

    // Original Python: re.compile(r"^PT(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?$", re.IGNORECASE). The digits are limited here,
    // so that a number is never too large to read.
    [GeneratedRegex(@"^PT(?:([0-9]{1,4})H)?(?:([0-9]{1,4})M)?(?:([0-9]{1,4})S)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IsoDuration();

    /// <summary>What a page says about a film. A value that is missing is <see langword="null"/>.</summary>
    private sealed record FilmData
    {
        public string? Title { get; init; }

        public string? SourceUrl { get; init; }

        public string? Poster { get; init; }

        public string? Description { get; init; }

        public string? Director { get; init; }

        public string? Duration { get; init; }

        public IReadOnlyList<string> Genres { get; init; } = [];

        public FilmData CompletedWith(FilmData other) => new()
        {
            Title = Title ?? other.Title,
            SourceUrl = SourceUrl ?? other.SourceUrl,
            Poster = Poster ?? other.Poster,
            Description = Description ?? other.Description,
            Director = Director ?? other.Director,
            Duration = Duration ?? other.Duration,
            Genres = Genres.Count > 0 ? Genres : other.Genres,
        };
    }

    /// <summary>Gathers the events of a film, which a page repeats once per showtime.</summary>
    private sealed class FilmCollector
    {
        private readonly List<string> _order = [];
        private readonly Dictionary<string, FilmData> _films = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SortedDictionary<DateOnly, SortedSet<TimeOnly>>> _times = new(StringComparer.Ordinal);

        public void Add(FilmData film, string? start)
        {
            string title = film.Title?.Trim() ?? string.Empty;
            string key = TitleNormalizer.Normalize(title);
            if (key.Length == 0 || !TryReadStart(start, out DateOnly date, out TimeOnly time))
            {
                return;
            }

            if (_films.TryGetValue(key, out FilmData? known))
            {
                _films[key] = known.CompletedWith(film);
            }
            else
            {
                _order.Add(key);
                _films[key] = film with { Title = title };
                _times[key] = [];
            }

            if (!_times[key].TryGetValue(date, out SortedSet<TimeOnly>? times))
            {
                _times[key][date] = times = [];
            }

            times.Add(time);
        }

        public IReadOnlyList<ScrapedFilm> Build(string cinemaSlug) =>
        [
            .. _order.Select(key => new ScrapedFilm
            {
                Title = _films[key].Title!,
                TitleNormalized = key,
                Poster = _films[key].Poster,
                Description = _films[key].Description,
                Genres = _films[key].Genres,
                Director = _films[key].Director,
                DurationMinutes = ReadMinutes(_films[key].Duration),
                Showings =
                [
                    .. _times[key].Select(day => new ScrapedShowing
                    {
                        CinemaSlug = cinemaSlug,
                        Date = day.Key,
                        Times = [.. day.Value],
                        SourceUrl = _films[key].SourceUrl,
                    }),
                ],
            }),
        ];
    }
}
