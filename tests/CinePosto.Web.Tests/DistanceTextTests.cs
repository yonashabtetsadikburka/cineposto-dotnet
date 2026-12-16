using System.Globalization;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Tests;

public sealed class DistanceTextTests
{
    private static readonly Translations Texts = Translations.Load(TestSite.WebRoot());

    [Theory]
    [InlineData(0, "nella tua città")]
    [InlineData(0.049, "nella tua città")]
    [InlineData(0.099, "nella tua città")]
    [InlineData(0.1, "a 100 m")]
    [InlineData(0.44, "a 400 m")]
    [InlineData(0.86, "a 900 m")]
    [InlineData(0.949, "a 900 m")]
    [InlineData(0.96, "a 1,0 km")]
    [InlineData(1, "a 1,0 km")]
    [InlineData(4, "a 4,0 km")]
    [InlineData(7.34, "a 7,3 km")]
    [InlineData(9.94, "a 9,9 km")]
    [InlineData(9.96, "a 10 km")]
    [InlineData(10, "a 10 km")]
    [InlineData(35.6, "a 36 km")]
    public void ADistance_IsWrittenByOneRule(double km, string expected)
    {
        Assert.Equal(expected, DistanceText.Of(km, Texts.For("it"), CultureInfo.GetCultureInfo("it-IT")));
    }

    [Theory]
    [InlineData(0.02, "in your town")]
    [InlineData(0.5, "500 m away")]
    [InlineData(4, "4.0 km away")]
    [InlineData(36, "36 km away")]
    public void InEnglish_TheSameRuleHasItsOwnWords(double km, string expected)
    {
        Assert.Equal(expected, DistanceText.Of(km, Texts.For("en"), CultureInfo.GetCultureInfo("en-GB")));
    }
}
