using CinePosto.Domain.Text;
using CinePosto.TestSupport;

namespace CinePosto.Domain.Tests.Text;

public class TitleNormalizerTests
{
    [Theory]
    [InlineData("Avatar", "Avatar", "avatar")]
    [InlineData("Avatar - 3D", "Avatar", "avatar")]
    [InlineData("AVATAR (3D)", "AVATAR (3D)", "avatar3d")]
    [InlineData("Il Signore degli Anelli", "Signore degli Anelli", "signoredeglianelli")]
    [InlineData("Star Wars: Il Risveglio della Forza", "Il Risveglio della Forza", "ilrisvegliodellaforza")]
    [InlineData("Fast & Furious 9", "Fast e Furious 9", "fastefurious9")]
    [InlineData("Fast&Furious", "Fast e Furious", "fastefurious")]
    [InlineData("Toy Story 4", "Toy Story 4", "toystory4")]
    [InlineData("2001", "2001", "2001")]
    [InlineData("2001: Odissea nello spazio", "2001: Odissea nello spazio", "2001odisseanellospazio")]
    [InlineData("Blade Runner (1982)", "Blade Runner", "bladerunner")]
    [InlineData("Blade Runner 2049", "Blade Runner", "bladerunner")]
    // Legacy quirk: without the 4K marker only the year part is stripped, leaving "(RIED" behind.
    [InlineData("Il Padrino (RIED. 2022)", "Padrino (RIED", "padrinoried")]
    [InlineData("Il Padrino 4K", "Padrino 4K", "padrino4k")]
    [InlineData("L’uomo che uccise Don Chisciotte", "L'uomo che uccise Don Chisciotte", "luomocheuccisedonchisciotte")]
    [InlineData("L&#39;uomo che non c&#39;era", "L'uomo che non c'era", "luomochenoncera")]
    [InlineData("Tom &amp; Jerry", "Tom e Jerry", "tomejerry")]
    [InlineData("Mission: Impossible - Dead Reckoning Parte Uno", "Mission: Impossible - Dead Reckoning Parte Uno", "missionimpossibledeadreckoningparteuno")]
    [InlineData("Dune - VOST", "Dune", "dune")]
    [InlineData("Dune - OV", "Dune", "dune")]
    [InlineData("   Oppenheimer   ", "Oppenheimer", "oppenheimer")]
    [InlineData("Barbie - IMAX 3D", "Barbie - IMAX 3D", "barbieimax3d")]
    [InlineData("Barbie - IMAX - 3D", "Barbie", "barbie")]
    [InlineData("The Marvels", "Marvels", "marvels")]
    [InlineData("Marvel Studios: Captain America", "Studios: Captain America", "studioscaptainamerica")]
    [InlineData("Pixar: Inside Out 2", "Pixar: Inside Out 2", "pixarinsideout2")]
    [InlineData("Disney: Wicked", "Disney: Wicked", "disneywicked")]
    [InlineData("Cinema Paradiso (C.A.)", "Cinema Paradiso (C.A.)", "cinemaparadisoca")]
    [InlineData("Mulholland Drive 4K (RIED. 2024)", "Mulholland Drive", "mulhollanddrive")]
    [InlineData("!!!", "", "")]
    [InlineData("Il Re Leone - Family", "Re Leone", "releone")]
    [InlineData("Napoleon - Live", "Napoleon", "napoleon")]
    [InlineData("Il Gladiatore II", "Gladiatore II", "gladiatoreii")]
    [InlineData("", "", "")]
    public void Parity_MatchesLegacyOutputs(string input, string expectedNormalized, string expectedKey)
    {
        Assert.Equal(expectedNormalized, TitleNormalizer.Normalize(input));
        Assert.Equal(expectedKey, TitleNormalizer.Key(input));
    }

    [Theory]
    [InlineData("  Hello   World  ", "Hello World")]
    [InlineData("FILM: The Beginning", "FILM: The Beginning")]
    [InlineData("Film (2024)", "Film")]
    [InlineData("", "")]
    public void Normalize_MatchesLegacyCases(string input, string expected)
    {
        Assert.Equal(expected, TitleNormalizer.Normalize(input));
    }

    [Theory]
    [InlineData("hello world", "helloworld")]
    [InlineData("Hello World", "helloworld")]
    [InlineData("  Hello   World  ", "helloworld")]
    [InlineData("", "")]
    public void Key_MatchesLegacyCases(string input, string expected)
    {
        Assert.Equal(expected, TitleNormalizer.Key(input));
    }

    [Fact]
    public void Key_AmpersandFoldsToE()
    {
        Assert.Equal(TitleNormalizer.Key("Amori e incantesimi 2"), TitleNormalizer.Key("AMORI & INCANTESIMI 2"));
        Assert.Equal("Tom e Jerry", TitleNormalizer.Normalize("Tom & Jerry"));
    }

    public static IEnumerable<object?[]> NumberedTitles() => TsvParityLoader.Load("title_numbers.tsv");

    /// <summary>The expected values come from the legacy code with only the two rules about numbers changed.</summary>
    [Theory]
    [MemberData(nameof(NumberedTitles))]
    public void Numbers_AreKeptInTitles(string input, string expectedNormalized, string expectedKey)
    {
        Assert.Equal(expectedNormalized, TitleNormalizer.Normalize(input));
        Assert.Equal(expectedKey, TitleNormalizer.Key(input));
    }

    [Theory]
    [InlineData("Amori e incantesimi", "Amori e incantesimi 2")]
    [InlineData("Toy Story 4", "Toy Story 5")]
    [InlineData("1917", "2012")]
    public void Key_TellsFilmsApartByTheirNumber(string a, string b)
    {
        Assert.NotEqual(TitleNormalizer.Key(a), TitleNormalizer.Key(b));
    }

    public static IEnumerable<object?[]> TitleKeys() => TsvParityLoader.Load("title_keys.tsv");

    /// <summary>
    /// The expected values come from the legacy code with the two rules about numbers changed, and the key without
    /// accents and without a language version at the end.
    /// </summary>
    [Theory]
    [MemberData(nameof(TitleKeys))]
    public void Key_LeavesOutAccentsAndLanguageVersions(string input, string expectedNormalized, string expectedKey)
    {
        Assert.Equal(expectedNormalized, TitleNormalizer.Normalize(input));
        Assert.Equal(expectedKey, TitleNormalizer.Key(input));
    }

    [Theory]
    [InlineData("I SWEAR – È PIÙ FORTE DI ME", "iswear")]
    [InlineData("I Swear - VOS", "iswear")]
    [InlineData("IL RE DEI RE. LA PIÙ GRANDE STORIA MAI RACCONTATA", "redeire")]
    [InlineData("DUNE: PART THREE (VO)", "dune")]
    [InlineData("Spider-Man: Brand New Day", "spiderman")]
    [InlineData("Dune", "dune")]
    [InlineData("- Senza titolo", "senzatitolo")]
    public void MainKey_IsTheKeyOfTheTitleBeforeTheSubtitle(string title, string expected)
    {
        Assert.Equal(expected, TitleNormalizer.MainKey(title));
    }

    [Theory]
    [InlineData("I Swear - VOS", "VOS")]
    [InlineData("I SWEAR (VOS)", "VOS")]
    [InlineData("I Swear – vos", "vos")]
    [InlineData("YOU CAN SEE EVERYTHING - Lingua originale", "Lingua originale")]
    [InlineData("Il Padrino - V.O.S.", "V.O.S.")]
    [InlineData("Dune - VOST - 3D", "VOST")]
    [InlineData("Amélie (Sub ITA)", "Sub ITA")]
    [InlineData("I swear", null)]
    [InlineData("Il Vostro Film", null)]
    [InlineData("Lingua originale", null)]
    [InlineData("Dune - 3D", null)]
    [InlineData("", null)]
    public void LanguageVersion_IsTheVersionAtTheEndOfTheTitle(string title, string? expected)
    {
        Assert.Equal(expected, TitleNormalizer.LanguageVersion(title));
    }

    [Theory]
    [InlineData("Succedera Questa Notte", "Succederà questa notte", "Succederà questa notte")]
    [InlineData("Succederà questa notte", "Succedera Questa Notte", "Succederà questa notte")]
    [InlineData("I Swear - VOS", "I swear", "I swear")]
    [InlineData("I swear", "I Swear - VOS", "I swear")]
    [InlineData("È andata così", "E Andata Così", "È andata così")]
    [InlineData("SCROOGE", "Scrooge", "Scrooge")]
    [InlineData("Scrooge", "SCROOGE", "Scrooge")]
    [InlineData("Club kid", "Club Kid", "Club Kid")]
    [InlineData("Sala: 𝐀 𝐂𝐚𝐫𝐨𝐥", "A Carol", "A Carol")]
    public void PreferredTitle_KeepsTheBetterWrittenTitle(string current, string candidate, string expected)
    {
        Assert.Equal(expected, TitleNormalizer.PreferredTitle(current, candidate));
    }

    [Fact]
    public void Normalize_RieditionWithout4K_LeavesPartialSuffix_LegacyQuirk()
    {
        Assert.Equal("Padrino (RIED", TitleNormalizer.Normalize("Il Padrino (RIED. 2022)"));
    }
}
