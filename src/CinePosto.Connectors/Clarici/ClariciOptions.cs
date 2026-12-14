namespace CinePosto.Connectors.Clarici;

/// <summary>Settings of the Clarici connector, with defaults read from the legacy source.</summary>
public sealed record ClariciOptions(
    string MoviesUrl = "https://www.cinemaclarici.it/backend/movies.json",
    string SettingsUrl = "https://www.cinemaclarici.it/backend/settings.json",
    string Venue = "Politeama",
    string SiteUrl = "https://www.cinemaclarici.it/",
    string CinemaSlug = "clarici-foligno",
    string CinemaName = "Multiplex Politeama Clarici")
{
    /// <summary>
    /// The same source read for the other venue of the family in Foligno: one file lists the showtimes of both.
    /// </summary>
    public ClariciOptions AtSupercinema() => this with
    {
        Venue = "Supercinema",
        CinemaSlug = "multisala-supercinema-clarici",
        CinemaName = "Multisala Supercinema",
    };
}
