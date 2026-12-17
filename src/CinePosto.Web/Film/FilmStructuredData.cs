using System.Globalization;
using System.Text.Json;
using CinePosto.Web.Catalog;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Film;

/// <summary>
/// The schema.org data of a film page (JSON-LD): the film (<c>Movie</c>) and its showings of the day shown
/// (<c>ScreeningEvent</c>), so that search engines can read them. Only what the sources give is written.
/// </summary>
public static class FilmStructuredData
{
    /// <summary>Most showings written, so that the page stays small.</summary>
    public const int MaxEvents = 100;

    // The default encoder escapes < > & and quotes, so the text cannot close the script element that holds it.
    private static readonly JsonSerializerOptions Options = new();

    // An object of the graph without its empty fields: a field the source does not give is not written.
    private static Dictionary<string, object?> Obj(Dictionary<string, object?> fields) =>
        fields.Where(f => f.Value is not null).ToDictionary(f => f.Key, f => f.Value);

    /// <summary>
    /// The JSON-LD of the film and of the showings of <paramref name="date"/> (all of them, whatever the filters).
    /// <paramref name="siteUrl"/> turns paths into addresses; without it the paths stay relative.
    /// </summary>
    public static string Build(FilmInfo film, string filmPath, DateOnly? date, IReadOnlyList<FilmCinemaCard> cards, string? siteUrl)
    {
        string Absolute(string path) => (siteUrl?.TrimEnd('/') ?? string.Empty) + path;
        Dictionary<string, object?> movie = Obj(new()
        {
            ["@type"] = "Movie",
            ["name"] = film.Title,
            ["url"] = Absolute(filmPath),
            ["image"] = film.Poster is string poster ? Absolute(poster) : null,
            ["description"] = film.Description,
            ["genre"] = film.Genres is { Count: > 0 } genres ? genres : null,
            ["duration"] = film.DurationMinutes is int minutes ? string.Create(CultureInfo.InvariantCulture, $"PT{minutes}M") : null,
            ["director"] = film.Director is string director ? Obj(new() { ["@type"] = "Person", ["name"] = director }) : null,
        });

        List<object> graph = [movie];
        if (date is DateOnly day)
        {
            graph.AddRange(cards
                .SelectMany(card => card.Tickets.Select(ticket => Obj(new()
                {
                    ["@type"] = "ScreeningEvent",
                    ["name"] = film.Title,
                    ["startDate"] = RomeClock.AtRome(day, ticket.Time).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture),
                    ["workPresented"] = Obj(new() { ["@type"] = "Movie", ["name"] = film.Title }),
                    ["inLanguage"] = ticket.Language == "ITA" ? "it" : null,
                    ["videoFormat"] = ticket.Format,
                    ["location"] = Obj(new()
                    {
                        ["@type"] = "MovieTheater",
                        ["name"] = card.Cinema.Name,
                        ["url"] = Absolute($"/cinema/{Uri.EscapeDataString(card.Cinema.Slug)}"),
                        ["address"] = Obj(new()
                        {
                            ["@type"] = "PostalAddress",
                            ["streetAddress"] = card.Cinema.Address,
                            ["addressLocality"] = card.Cinema.City,
                            ["addressCountry"] = "IT",
                        }),
                    }),
                })))
                .Take(MaxEvents));
        }

        return JsonSerializer.Serialize(Obj(new() { ["@context"] = "https://schema.org", ["@graph"] = graph }), Options);
    }
}
