namespace CinePosto.Web.Pages;

/// <summary>
/// The model of the partial <c>_Poster</c>: the address of a poster, or null, and the words of the placeholder. A record,
/// because a partial given a null model would receive the model of its page.
/// </summary>
public sealed record PosterView(string? Src, string Missing);
