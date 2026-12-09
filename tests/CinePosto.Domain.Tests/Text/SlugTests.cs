using CinePosto.Domain.Text;

namespace CinePosto.Domain.Tests.Text;

// Slugs are new behaviour, not a port: the legacy project had no film addresses, so there is no parity file.
public class SlugTests
{
    [Theory]
    [InlineData("La Mappa di Vetro", "la-mappa-di-vetro")]
    [InlineData("BEHEMOTH! UNA VITA. DA RICOMPORRE.", "behemoth-una-vita-da-ricomporre")]
    [InlineData("Perché non ci credo", "perche-non-ci-credo")]
    [InlineData("L’uomo che uccise Don Chisciotte", "l-uomo-che-uccise-don-chisciotte")]
    [InlineData("L'alba sulla mietitura", "l-alba-sulla-mietitura")]
    [InlineData("Hunger Games: l'alba", "hunger-games-l-alba")]
    [InlineData("Fast & Furious 9", "fast-furious-9")]
    [InlineData("2001: Odissea nello spazio", "2001-odissea-nello-spazio")]
    [InlineData("  Nebbia   sul  Lago  ", "nebbia-sul-lago")]
    [InlineData("Straße, Æon, Øresund, Łódź", "strasse-aeon-oresund-lodz")]
    [InlineData("Zoë & Señor Müller", "zoe-senor-muller")]
    [InlineData("WALL·E", "wall-e")]
    [InlineData("-- Titolo --", "titolo")]
    public void From_WritesLowercaseAsciiWordsSeparatedByDashes(string title, string expected)
    {
        Assert.Equal(expected, Slug.From(title));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!!!")]
    [InlineData("千と千尋の神隠し")]
    public void From_ATextWithoutUsableCharacters_GivesTheFallback(string? title)
    {
        Assert.Equal(Slug.Fallback, Slug.From(title));
    }

    [Fact]
    public void From_ALongTitle_IsCutAtADash()
    {
        string title = string.Join(' ', Enumerable.Repeat("parola", 30));

        string slug = Slug.From(title);

        Assert.True(slug.Length <= Slug.MaxLength, $"{slug.Length} characters");
        Assert.False(slug.EndsWith('-'));
        Assert.All(slug.Split('-'), word => Assert.Equal("parola", word));
    }

    [Fact]
    public void From_ALongWordWithoutDashes_IsCutAtTheLimit()
    {
        Assert.Equal(new string('a', Slug.MaxLength), Slug.From(new string('a', 200)));
    }

    [Theory]
    [InlineData(1, "nebbia")]
    [InlineData(2, "nebbia-2")]
    [InlineData(12, "nebbia-12")]
    public void WithNumber_AddsTheNumberFromTheSecondCopy(int number, string expected)
    {
        Assert.Equal(expected, Slug.WithNumber("nebbia", number));
    }

    [Fact]
    public void WithNumber_RejectsZero()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Slug.WithNumber("nebbia", 0));
    }
}
