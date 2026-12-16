namespace CinePosto.Domain.Images;

/// <summary>Which of two posters of one film to show, by their sizes.</summary>
public static class PosterChoice
{
    /// <summary>The narrowest poster shape: height over width. A 2:3 poster is 1.5.</summary>
    public const double MinRatio = 1.3;

    /// <summary>The tallest poster shape: height over width.</summary>
    public const double MaxRatio = 1.6;

    /// <summary>A poster of the cinema lower than this, in pixels, is too small to be shown large.</summary>
    public const int MinHeight = 600;

    /// <summary>
    /// Returns true when the poster of the catalogue is to be shown instead of the poster of the cinemas: there is no
    /// poster of the cinemas, or its size is known and it is lower than <see cref="MinHeight"/> or not upright (a scene
    /// of the film). A poster of unknown size is kept: nothing says it is worse.
    /// </summary>
    public static bool ShowsCataloguePoster(bool hasCinemaPoster, ImageSize? cinemaPosterSize) =>
        !hasCinemaPoster || cinemaPosterSize is { } size && (size.Height < MinHeight || size.Height <= size.Width);

    /// <summary>
    /// Returns true when the candidate is to be shown instead of the current poster. A poster with the shape of a poster
    /// (near 2:3) comes first, then another upright image, then an image of unknown size, then a landscape image; of two
    /// alike, the taller. When they are as good, the candidate, as the newer: so two images of unknown size behave as
    /// before sizes were known.
    /// </summary>
    public static bool PrefersCandidate(ImageSize? current, ImageSize? candidate) => Rank(candidate).CompareTo(Rank(current)) >= 0;

    /// <summary>Returns true when the size has the shape of a poster.</summary>
    public static bool IsPosterShaped(ImageSize size)
    {
        if (size.Width <= 0 || size.Height <= 0)
        {
            return false;
        }

        double ratio = (double)size.Height / size.Width;
        return ratio is >= MinRatio and <= MaxRatio;
    }

    private static (int Shape, int Height) Rank(ImageSize? size) => size switch
    {
        null => (1, 0),
        { } s when IsPosterShaped(s) => (3, s.Height),
        { } s when s.Height > s.Width => (2, s.Height),
        { } s => (0, s.Height),
    };
}
