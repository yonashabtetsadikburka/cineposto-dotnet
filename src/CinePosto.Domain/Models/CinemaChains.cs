namespace CinePosto.Domain.Models;

/// <summary>
/// The cinema chains the site tells apart, as stored in <see cref="Cinema.Chain"/>. Only large chains get a value (and
/// on the pages, a color); every other cinema is independent.
/// </summary>
public static class CinemaChains
{
    /// <summary>UCI Cinemas.</summary>
    public const string Uci = "uci";

    /// <summary>The Space Cinema.</summary>
    public const string TheSpace = "the-space";
}
