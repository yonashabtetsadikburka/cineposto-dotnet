using System.Text;
using System.Text.RegularExpressions;
using CinePosto.Web.Catalog;

namespace CinePosto.Web.Tests;

public sealed partial class CinemaLogosTests
{
    [Fact]
    public void ACinemaWithItsOwnLogo_GetsItWithTheGroundItWasDrawnFor()
    {
        Assert.Equal(new CinemaLogo("/assets/cinemas/cinema-zenith.png", "dark"), CinemaLogos.Of("cinema-zenith", null));
        Assert.Equal(new CinemaLogo("/assets/cinemas/postmodernissimo.svg", "light"), CinemaLogos.Of("postmodernissimo", null));
    }

    [Fact]
    public void TheTwoHallsOfClarici_ShareTheirLogo()
    {
        Assert.Equal(CinemaLogos.Of("clarici-foligno", null), CinemaLogos.Of("multisala-supercinema-clarici", null));
    }

    [Fact]
    public void ACinemaOfAChain_GetsTheLogoOfTheChainOnItsColor()
    {
        Assert.Equal(new CinemaLogo("/assets/uci.png", null), CinemaLogos.Of("uci-perugia", "uci"));
        Assert.Equal(new CinemaLogo("/assets/the-space.jpg", null), CinemaLogos.Of("the-space-terni", "the-space"));
    }

    [Fact]
    public void TheCinemasOfCinegatti_HaveTheCatOfTheGroup()
    {
        CinemaLogo cat = new("/assets/cinemas/cinegatti.png", "light");

        Assert.Equal(cat, CinemaLogos.Of("cinema-melies", null));
        Assert.Equal(cat, CinemaLogos.Of("sant-angelo-cinematografo", null));
        Assert.Equal(cat, CinemaLogos.Of("nuovo-cinema-carpine", null));
    }

    [Theory]
    [InlineData("cinema-caporali", null)]
    [InlineData("multisala-corso", null)]
    [InlineData("cinema-monicelli", null)]
    [InlineData("not-a-cinema", null)]
    public void ACinemaWithoutALogo_GetsNone(string slug, string? chain)
    {
        Assert.Null(CinemaLogos.Of(slug, chain));
    }

    [Fact]
    public void EveryLogo_IsAFileOfTheSite_ASmallImage_AndHasAKnownGround()
    {
        foreach (CinemaLogo logo in CinemaLogos.All)
        {
            string path = Path.Combine(TestSite.WebRoot(), logo.Path.TrimStart('/'));
            Assert.True(File.Exists(path), $"{logo.Path} is missing");
            byte[] bytes = File.ReadAllBytes(path);
            Assert.InRange(bytes.Length, 1, 250 * 1024);
            Assert.True(IsPng(bytes) || IsJpeg(bytes) || IsSvg(bytes), $"{logo.Path} is not a PNG, a JPEG or an SVG");
            Assert.Contains(logo.Plate, new[] { null, "light", "dark" });
        }
    }

    [Fact]
    public void NoSvgLogo_CanRunCodeOrLoadAnythingElse()
    {
        // The files are served by the site: opened by themselves, the code of an SVG would run on its address.
        foreach (string path in Directory.GetFiles(Path.Combine(TestSite.WebRoot(), "assets", "cinemas"), "*.svg"))
        {
            string text = File.ReadAllText(path);
            Assert.False(Unsafe().IsMatch(text), $"{Path.GetFileName(path)} has a script, an event handler or an outside reference");
        }
    }

    [Fact]
    public void EveryFileOfTheCinemaLogos_IsUsed()
    {
        HashSet<string> used = [.. CinemaLogos.All.Select(logo => logo.Path)];
        foreach (string path in Directory.GetFiles(Path.Combine(TestSite.WebRoot(), "assets", "cinemas")))
        {
            Assert.Contains("/assets/cinemas/" + Path.GetFileName(path), used);
        }
    }

    private static bool IsPng(byte[] bytes) => bytes.AsSpan().StartsWith((byte[])[0x89, 0x50, 0x4E, 0x47]);

    private static bool IsJpeg(byte[] bytes) => bytes.AsSpan().StartsWith((byte[])[0xFF, 0xD8, 0xFF]);

    private static bool IsSvg(byte[] bytes) => Encoding.UTF8.GetString(bytes).Contains("<svg", StringComparison.Ordinal);

    [GeneratedRegex(@"<script|javascript:|\son[a-z]+\s*=|<foreignObject|<image|(?:xlink:)?href\s*=\s*[""'](?!#)", RegexOptions.IgnoreCase)]
    private static partial Regex Unsafe();
}
