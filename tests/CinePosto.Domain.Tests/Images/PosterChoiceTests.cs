using CinePosto.Domain.Images;

namespace CinePosto.Domain.Tests.Images;

public class PosterChoiceTests
{
    public static TheoryData<ImageSize?, ImageSize?, bool> Cases() => new()
    {
        // A poster beats a small poster, a landscape image and an unknown image.
        { new ImageSize(360, 530), new ImageSize(1000, 1500), true },
        { new ImageSize(1000, 1500), new ImageSize(360, 530), false },
        { new ImageSize(1024, 576), new ImageSize(360, 530), true },
        { new ImageSize(360, 530), new ImageSize(1024, 576), false },
        { null, new ImageSize(360, 530), true },
        { new ImageSize(360, 530), null, false },

        // An upright image that is too narrow is better than a landscape one, worse than a poster.
        { new ImageSize(1024, 576), new ImageSize(500, 1200), true },
        { new ImageSize(500, 1200), new ImageSize(300, 450), true },

        // An unknown image is better than a landscape one; two alike: the candidate, as before.
        { new ImageSize(1024, 576), null, true },
        { null, null, true },
        { new ImageSize(1000, 1500), new ImageSize(1000, 1500), true },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void PrefersCandidate_KeepsTheTallerPosterShapedImage(ImageSize? current, ImageSize? candidate, bool expected)
    {
        Assert.Equal(expected, PosterChoice.PrefersCandidate(current, candidate));
    }

    [Theory]
    [InlineData(false, null, null, true)]
    [InlineData(true, 360, 530, true)]
    [InlineData(true, 1024, 576, true)]
    [InlineData(true, 600, 600, true)]
    [InlineData(true, 400, 599, true)]
    [InlineData(true, 400, 600, false)]
    [InlineData(true, 1000, 1500, false)]
    [InlineData(true, 500, 1200, false)]
    [InlineData(true, null, null, false)]
    public void ShowsCataloguePoster_WhenThePosterOfTheCinemaIsMissingSmallOrNotUpright(bool hasPoster, int? width, int? height, bool expected)
    {
        ImageSize? size = width is { } w && height is { } h ? new ImageSize(w, h) : null;

        Assert.Equal(expected, PosterChoice.ShowsCataloguePoster(hasPoster, size));
    }

    [Theory]
    [InlineData(1000, 1500, true)]
    [InlineData(1000, 1300, true)]
    [InlineData(1000, 1600, true)]
    [InlineData(1000, 1290, false)]
    [InlineData(1000, 1610, false)]
    [InlineData(1024, 576, false)]
    [InlineData(0, 100, false)]
    public void IsPosterShaped_IsTrueNear2To3(int width, int height, bool expected)
    {
        Assert.Equal(expected, PosterChoice.IsPosterShaped(new ImageSize(width, height)));
    }
}
