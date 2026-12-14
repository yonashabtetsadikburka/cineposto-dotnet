using CinePosto.Connectors.Pages;

namespace CinePosto.Connectors.SchemaOrg;

/// <summary>The settings of one cinema whose website marks up its showtimes with schema.org.</summary>
/// <param name="CinemaSlug">Slug of the cinema in the catalog.</param>
/// <param name="CinemaName">Name of the cinema.</param>
/// <param name="BaseUrl">Address of the website: relative links are completed with it, and film pages must be on it.</param>
/// <param name="ProgrammeUrl">The page that lists the showtimes.</param>
/// <param name="FallbackUrl">A second page, read only when the first one has no showtime.</param>
/// <param name="ReadsFilmPages">Whether a missing or short synopsis is looked for in the page of the film.</param>
public sealed record SchemaOrgOptions(
    string CinemaSlug,
    string CinemaName,
    string BaseUrl,
    string ProgrammeUrl,
    string? FallbackUrl = null,
    bool ReadsFilmPages = true)
{
    /// <summary>Pause before each request after the first one of a run.</summary>
    public TimeSpan RequestDelay { get; init; } = WebsiteReader.DefaultDelay;

    /// <summary>Cinema Zenith, in Perugia.</summary>
    public static SchemaOrgOptions Zenith { get; } = new(
        "cinema-zenith", "Cinema Zenith", "https://cinemazenith.it", "https://cinemazenith.it/",
        FallbackUrl: "https://cinemazenith.it/programmazione-settimana/");

    /// <summary>Cinema Esperia, in Bastia Umbra.</summary>
    public static SchemaOrgOptions Esperia { get; } = new(
        "cinema-esperia", "Cinema Esperia", "https://www.cinemaesperiabastia.it", "https://www.cinemaesperiabastia.it/");

    /// <summary>Cinema Teatro Concordia, in Marsciano.</summary>
    public static SchemaOrgOptions Concordia { get; } = new(
        "cinema-teatro-concordia", "Cinema Teatro Concordia", "https://www.cineconcordia.it", "https://www.cineconcordia.it/");

    /// <summary>Nuovo Cinema Castello, in Città di Castello.</summary>
    public static SchemaOrgOptions Castello { get; } = new(
        "nuovo-cinema-castello", "Nuovo Cinema Castello", "https://www.nuovocinemacastello.it", "https://www.nuovocinemacastello.it/");

    /// <summary>Cinema Nido dell'Aquila, in Todi.</summary>
    public static SchemaOrgOptions NidoDellAquila { get; } = new(
        "cinema-nido-dell-aquila", "Cinema Nido dell'Aquila", "https://www.cinemanidodellaquila.it", "https://www.cinemanidodellaquila.it/");

    /// <summary>Cinema al Ridotto, in Assisi. Its programme page has the whole synopsis already.</summary>
    public static SchemaOrgOptions RidottoAssisi { get; } = new(
        "cinema-ridotto-assisi", "Cinema al Ridotto", "https://www.16noniassisi.it", "https://www.16noniassisi.it/programmazione/",
        ReadsFilmPages: false);

    /// <summary>Every cinema read by <see cref="SchemaOrgConnector"/>.</summary>
    public static IReadOnlyList<SchemaOrgOptions> All { get; } = [Zenith, Esperia, Concordia, Castello, NidoDellAquila, RidottoAssisi];
}
