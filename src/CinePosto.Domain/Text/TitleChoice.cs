namespace CinePosto.Domain.Text;

/// <summary>
/// Which title a film shows. The title of the catalogue (TMDB, in Italian) is used only when it is the same title as the
/// one of the cinemas apart from capitals, accents and punctuation (<see cref="TitleNormalizer.Key"/>): it then gives
/// the accents and capitals the cinemas lost ("SUCCEDERA QUESTA NOTTE" becomes "Succederà questa notte"). A different
/// title, a translation or another film found by the search, never replaces the title of the cinemas.
/// </summary>
public static class TitleChoice
{
    /// <summary>The title to show.</summary>
    public static string Displayed(string title, string? catalogueTitle)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (string.IsNullOrWhiteSpace(catalogueTitle))
        {
            return title;
        }

        string key = TitleNormalizer.Key(title);
        return key.Length > 0 && key == TitleNormalizer.Key(catalogueTitle) ? catalogueTitle.Trim() : title;
    }
}
