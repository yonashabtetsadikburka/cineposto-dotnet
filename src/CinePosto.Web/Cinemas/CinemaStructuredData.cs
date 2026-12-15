using System.Globalization;
using System.Text.Json;
using CinePosto.Web.Catalog;
using CinePosto.Web.Home;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Cinemas;

/// <summary>
/// The schema.org data of a cinema page (JSON-LD): the cinema (<c>MovieTheater</c>) and its showings of the day shown
/// (<c>ScreeningEvent</c>). Only what the sources give is written.
/// </summary>
public static class CinemaStructuredData
{
    /// <summary>Most showings written, so that the page stays small.</summary>
    public const int MaxEvents = 100;

    // The default encoder escapes < > & and quotes, so the text cannot close the script element that holds it.
    private static readonly JsonSerializerOptions Options = new();

    private static Dictionary<string, object?> Obj(Dictionary<string, object?> fields) =>
        fields.Where(f => f.Value is not null).ToDictionary(f => f.Key, f => f.Value);

    /// <summary>
    /// The JSON-LD of the cinema and of every showing of <paramref name="date"/>. <paramref name="siteUrl"/> turns paths
    /// into addresses; without it the paths stay relative.
    /// </summary>
    public static string Build(CinemaInfo cinema, string cinemaPath, DateOnly? date, IReadOnlyList<ProgrammeEntry>? programme, string? siteUrl)
    {
        ArgumentNullException.ThrowIfNull(cinema);
        string Absolute(string path) => (siteUrl?.TrimEnd('/') ?? string.Empty) + path;
        Dictionary<string, object?> theater = Obj(new()
        {
            ["@type"] = "MovieTheater",
            ["name"] = cinema.Name,
            ["url"] = Absolute(cinemaPath),
            ["sameAs"] = HomeModel.WebUrl(cinema.Website),
            ["address"] = Obj(new()
            {
                ["@type"] = "PostalAddress",
                ["streetAddress"] = cinema.Address,
                ["addressLocality"] = cinema.City,
                ["addressRegion"] = cinema.Region,
                ["addressCountry"] = "IT",
            }),
            ["geo"] = cinema.Latitude == 0 && cinema.Longitude == 0 ? null : Obj(new()
            {
                ["@type"] = "GeoCoordinates",
                ["latitude"] = cinema.Latitude,
                ["longitude"] = cinema.Longitude,
            }),
        });

        List<object> graph = [theater];
        if (date is DateOnly day && programme is not null)
        {
            graph.AddRange(programme
                .SelectMany(entry => entry.Rows.SelectMany(row => row.Times.Select(ticket => Obj(new()
                {
                    ["@type"] = "ScreeningEvent",
                    ["name"] = entry.Film.Title,
                    ["startDate"] = RomeClock.AtRome(day, ticket.Time).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture),
                    ["workPresented"] = Obj(new()
                    {
                        ["@type"] = "Movie",
                        ["name"] = entry.Film.Title,
                        ["url"] = Absolute($"/film/{Uri.EscapeDataString(entry.Film.Slug)}"),
                    }),
                    ["inLanguage"] = ticket.Language == "ITA" ? "it" : null,
                    ["videoFormat"] = ticket.Format,
                    ["offers"] = ticket.Url is string url ? Obj(new() { ["@type"] = "Offer", ["url"] = url }) : null,
                    ["location"] = Obj(new() { ["@type"] = "MovieTheater", ["name"] = cinema.Name, ["url"] = Absolute(cinemaPath) }),
                }))))
                .Take(MaxEvents));
        }

        return JsonSerializer.Serialize(Obj(new() { ["@context"] = "https://schema.org", ["@graph"] = graph }), Options);
    }
}
