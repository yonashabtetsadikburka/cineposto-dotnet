using CinePosto.Web.Pages;
using CinePosto.Web.Preferences;
using CinePosto.Web.Texts;

namespace CinePosto.Web.Tests;

public sealed class TranslatorTests
{
    private static readonly Translations Texts = Translations.Load(TestSite.WebRoot());

    [Fact]
    public void ATextIsTakenFromTheLanguage_WithItsPlaceholdersFilled()
    {
        Assert.Equal("Oggi", Texts.For("it")["nav.home"]);
        Assert.Equal("Today", Texts.For("en")["nav.home"]);
        Assert.Equal("Nebbia — CinePosto", Texts.For("it").Format("page.titleFormat", ("page", "Nebbia")));
    }

    [Theory]
    [InlineData("it", 1, "1 proiezione")]
    [InlineData("it", 4, "4 proiezioni")]
    [InlineData("it", 0, "0 proiezioni")]
    [InlineData("en", 1, "1 showing")]
    [InlineData("en", 2, "2 showings")]
    public void APluralKey_IsChosenByCount(string language, int count, string expected)
    {
        Assert.Equal(expected, Texts.For(language).Format("cinema.showingsCount", ("count", count)));
    }

    [Fact]
    public void AnUnknownLanguage_IsItalian_AndAnUnknownKeyIsShownAsItIs()
    {
        Assert.Equal("it", Texts.For("fr").Language);
        Assert.Equal("no.such.key", Texts.For("en")["no.such.key"]);
    }

    [Fact]
    public void AMissingTranslation_IsTakenFromItalian()
    {
        Translator english = new("en", new Dictionary<string, string>(), new Dictionary<string, string> { ["only"] = "solo {x}" });

        Assert.Equal("solo 1", english.Format("only", ("x", 1)));
        Assert.Equal("{y}", new Translator("it", new Dictionary<string, string> { ["k"] = "{y}" }, null).Format("k", ("x", 1)));
    }
}

public sealed class PreferencesTests
{
    [Theory]
    [InlineData("/", "/")]
    [InlineData("/film/nebbia?x=1#orari", "/film/nebbia?x=1#orari")]
    [InlineData("/cerca?q=citt%C3%A0", "/cerca?q=citt%C3%A0")]
    [InlineData("/cerca?q=città", "/")]
    [InlineData("//example.test", "/")]
    [InlineData("/\\example.test", "/")]
    [InlineData("https://example.test", "/")]
    [InlineData("/film\r\nSet-Cookie: x=1", "/")]
    [InlineData(null, "/")]
    public void LocalOrHome_KeepsOnlyEscapedPathsOfThisSite(string? url, string expected)
    {
        Assert.Equal(expected, SitePreferences.LocalOrHome(url));
    }

    [Theory]
    [InlineData("Perugia", true)]
    [InlineData("", true)]
    [InlineData("Perugia\n", false)]
    [InlineData(null, false)]
    public void IsValidCity_RejectsControlCharacters(string? city, bool expected)
    {
        Assert.Equal(expected, SitePreferences.IsValidCity(city));
        Assert.False(SitePreferences.IsValidCity(new string('a', SitePreferences.MaxCityLength + 1)));
    }
}

public sealed class FilmPageTests
{
    [Fact]
    public void Shorten_KeepsAShortText_AndCutsALongOneAtAWord()
    {
        Assert.Null(FilmModel.Shorten("  "));
        Assert.Equal("Una trama breve.", FilmModel.Shorten(" Una  trama\nbreve. "));

        string cut = FilmModel.Shorten(string.Join(' ', Enumerable.Repeat("parola", 60)))!;

        Assert.True(cut.Length <= FilmModel.DescriptionLength, $"{cut.Length} characters");
        Assert.EndsWith("parola…", cut);
    }
}
