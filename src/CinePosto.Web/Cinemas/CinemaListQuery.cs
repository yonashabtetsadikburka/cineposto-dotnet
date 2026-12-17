using System.Globalization;

namespace CinePosto.Web.Cinemas;

/// <summary>The search, the filters, the order and the page of the list of cinemas, as the address carries them.</summary>
/// <param name="Text">What the visitor looks for: a cinema or a city.</param>
/// <param name="Chain"><c>uci</c>, <c>the-space</c> or <c>indipendenti</c>, or null for all.</param>
/// <param name="OpenToday">Only the cinemas with showings today.</param>
/// <param name="Sort"><c>distanza</c>, <c>nome</c> or <c>film</c>, or null for the default.</param>
/// <param name="Everywhere">Every cinema, whatever the area of the visitor: "Tutta Italia" of the menu "Esplora".</param>
/// <param name="Page">The page, from 1.</param>
/// <param name="Area">The part of the map that is searched, or null. Only the map uses it.</param>
public sealed record CinemaListQuery(
    string? Text = null,
    string? Chain = null,
    bool OpenToday = false,
    string? Sort = null,
    bool Everywhere = false,
    int Page = 1,
    MapArea? Area = null)
{
    public const string Independents = "indipendenti";

    public const string ByDistance = "distanza";
    public const string ByName = "nome";
    public const string ByFilms = "film";

    // The value of "raggio" that looks everywhere. A distance in the address is ignored: it belongs to the area.
    private const string EverywhereText = "tutti";

    /// <summary>The chains offered as filters.</summary>
    public static readonly IReadOnlyList<string> Chains = ["uci", "the-space", Independents];

    /// <summary>
    /// Reads the query of the address. A value that is not one of the known ones is ignored, so an old or hand-made
    /// address still shows the page.
    /// </summary>
    public static CinemaListQuery Read(string? text, string? chain, string? openToday, string? sort, string? radius, string? page, string? area = null) => new(
        string.IsNullOrWhiteSpace(text) ? null : text.Trim(),
        chain is not null && Chains.Contains(chain) ? chain : null,
        openToday == "1",
        sort is ByDistance or ByName or ByFilms ? sort : null,
        radius == EverywhereText,
        int.TryParse(page, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 1 ? number : 1,
        MapArea.Parse(area));

    /// <summary>True when the text or a filter (not the order) narrows the list.</summary>
    public bool IsNarrowed => Text is not null || Chain is not null || OpenToday;

    /// <summary>The values that are set, with their names in the address. The first page is not written.</summary>
    public IReadOnlyList<(string Name, string Value)> Fields()
    {
        List<(string Name, string? Value)> fields =
        [
            ("q", Text),
            ("catena", Chain),
            ("oggi", OpenToday ? "1" : null),
            ("ordina", Sort),
            ("raggio", Everywhere ? EverywhereText : null),
            ("area", Area?.ToString()),
            ("pagina", Page > 1 ? Page.ToString(CultureInfo.InvariantCulture) : null),
        ];
        return [.. fields.Where(f => f.Value is not null).Select(f => (f.Name, f.Value!))];
    }
}
