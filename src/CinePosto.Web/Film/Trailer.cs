using System.Text.RegularExpressions;
using CinePosto.Web.Catalog;

namespace CinePosto.Web.Film;

/// <summary>
/// The trailer of a film: the id of a YouTube video, played in the privacy-enhanced player (youtube-nocookie.com) only
/// when the visitor presses "Riproduci". The page itself never loads anything from YouTube.
/// </summary>
public static partial class Trailer
{
    /// <summary>The terms of YouTube, which apply to whoever plays the video.</summary>
    public const string YouTubeTerms = "https://www.youtube.com/t/terms";

    /// <summary>The privacy policy of Google, which runs the player.</summary>
    public const string GooglePrivacy = "https://policies.google.com/privacy";

    /// <summary>The video id of the film, or null when it has none or what the Api sent is not a YouTube video id.</summary>
    public static string? KeyOf(FilmInfo film) => film.TrailerKey is string key && Pattern().IsMatch(key) ? key : null;

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
