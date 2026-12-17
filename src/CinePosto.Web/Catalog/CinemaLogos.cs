namespace CinePosto.Web.Catalog;

/// <summary>
/// A logo and the ground it was drawn for: <c>light</c> for a dark logo, <c>dark</c> for a light one, or null when the
/// logo fills its round by itself (the chains, on their own color).
/// </summary>
public sealed record CinemaLogo(string Path, string? Plate);

/// <summary>
/// The logos of the cinemas, saved in <c>web/assets/cinemas/</c> from the websites of the cinemas (the sources are
/// listed in the requirements, section 9). A cinema without one gets its initials.
/// </summary>
public static class CinemaLogos
{
    private const string Folder = "/assets/cinemas/";

    // The icon or symbol of the cinema where it has one: a whole logo with its name is not readable in a round of 48px.
    private static readonly Dictionary<string, CinemaLogo> ByCinema = new(StringComparer.Ordinal)
    {
        ["clarici-foligno"] = new(Folder + "clarici.png", "dark"),
        ["multisala-supercinema-clarici"] = new(Folder + "clarici.png", "dark"),
        ["cinema-zenith"] = new(Folder + "cinema-zenith.png", "dark"),
        ["postmodernissimo"] = new(Folder + "postmodernissimo.svg", "light"),
        ["cinema-metropolis"] = new(Folder + "cinema-metropolis.png", "light"),
        ["cinema-esperia"] = new(Folder + "cinema-esperia.png", "light"),
        ["cinema-astra-gubbio"] = new(Folder + "cinema-astra-gubbio.png", "light"),
        ["cinema-sala-frau"] = new(Folder + "cinema-sala-frau.png", "light"),
        ["nuovo-cinema-castello"] = new(Folder + "nuovo-cinema-castello.svg", "light"),
        ["cinema-sala-pegasus"] = new(Folder + "cinema-sala-pegasus.svg", "dark"),
        ["politeama-lucioli"] = new(Folder + "politeama-lucioli.svg", "light"),
        ["cinema-teatro-concordia"] = new(Folder + "cinema-teatro-concordia.png", "light"),
        ["cinema-nido-dell-aquila"] = new(Folder + "cinema-nido-dell-aquila.png", "light"),

        // The cinemas of Cinegatti have the cat of the group: their own logos are their long names. They stay
        // independent cinemas in the data, so the logo is given to each of them.
        ["cinema-melies"] = new(Folder + "cinegatti.png", "light"),
        ["sant-angelo-cinematografo"] = new(Folder + "cinegatti.png", "light"),
        ["nuovo-cinema-carpine"] = new(Folder + "cinegatti.png", "light"),
    };

    private static readonly Dictionary<string, CinemaLogo> ByChain = new(StringComparer.Ordinal)
    {
        ["uci"] = new("/assets/uci.png", null),
        ["the-space"] = new("/assets/the-space.jpg", null),
    };

    /// <summary>The logo of the cinema, else the logo of its chain, else null: then the cinema gets its initials.</summary>
    public static CinemaLogo? Of(string slug, string? chain) =>
        ByCinema.GetValueOrDefault(slug) ?? (chain is null ? null : ByChain.GetValueOrDefault(chain));

    /// <summary>Every logo, for the tests that check the files.</summary>
    public static IEnumerable<CinemaLogo> All => ByCinema.Values.Concat(ByChain.Values);
}
