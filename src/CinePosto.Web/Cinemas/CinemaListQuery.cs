using System.Globalization;

namespace CinePosto.Web.Cinemas;

/// <summary>The search, the filters, the order and the page of the list of cinemas, as the address carries them.</summary>
/// <param name="Text">What the visitor looks for: a cinema or a city.</param>
/// <param name="Chain"><c>uci</c>, <c>the-space</c> or <c>indipendenti</c>, or null for all.</param>
/// <param name="OpenToday">Only the cinemas with showings today.</param>
/// <param name="Sort"><c>distanza</c>, <c>nome</c> or <c>film</c>, or null for the default.</param>
/// <param name="Radius">One of <see cref="Radii"/>, <see cref="Everywhere"/>, or null for the default.</param>
/// <param name="Page">The page, from 1.</param>
/// <param name="Area">The part of the map that is searched, or null. Only the map uses it.</param>
public sealed record CinemaListQuery(
    string? Text = null,
    string? Chain = null,
    bool OpenToday = false,
    string? Sort = null,
    int? Radius = null,
    int Page = 1,
    MapArea? Area = null)
{
    public const string Independents = "indipendenti";

    public const string ByDistance = "distanza";
    public const string ByName = "nome";
    public const string ByFilms = "film";

    /// <summary>The value of <see cref="Radius"/> that looks everywhere.</summary>
    public const int Everywhere = 0;

    private const string EverywhereText = "tutti";

    /// <summary>How far from the visitor the list looks, in kilometres: the first one, then wider on request.</summary>
    public static readonly IReadOnlyList<int> Radii = [30, 50, 100];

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
        radius == EverywhereText ? Everywhere
            : int.TryParse(radius, NumberStyles.None, CultureInfo.InvariantCulture, out int km) && Radii.Contains(km) ? km : null,
        int.TryParse(page, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 1 ? number : 1,
        MapArea.Parse(area));

    /// <summary>True when the text or a filter (not the order, not the radius) narrows the list.</summary>
    public bool IsNarrowed => Text is not null || Chain is not null || OpenToday;

    /// <summary>The radius after the given one, or <see cref="Everywhere"/> after the widest.</summary>
    public static int Wider(int radius) => Radii.FirstOrDefault(r => r > radius, Everywhere);

    /// <summary>The values that are set, with their names in the address. The first page is not written.</summary>
    public IReadOnlyList<(string Name, string Value)> Fields()
    {
        List<(string Name, string? Value)> fields =
        [
            ("q", Text),
            ("catena", Chain),
            ("oggi", OpenToday ? "1" : null),
            ("ordina", Sort),
            ("raggio", Radius switch
            {
                null => null,
                Everywhere => EverywhereText,
                int km => km.ToString(CultureInfo.InvariantCulture),
            }),
            ("area", Area?.ToString()),
            ("pagina", Page > 1 ? Page.ToString(CultureInfo.InvariantCulture) : null),
        ];
        return [.. fields.Where(f => f.Value is not null).Select(f => (f.Name, f.Value!))];
    }
}
