using CinePosto.Domain.Text;
using CinePosto.TestSupport;

namespace CinePosto.Domain.Tests.Parity;

public class TitleMatcherTests
{
    public static IEnumerable<object?[]> FuzzyMatchCases() =>
        TsvParityLoader.Load("fuzzy_match.tsv")
            .Select(row => new object?[] { row[0], row[1], bool.Parse(row[2]!) });

    [Theory]
    [MemberData(nameof(FuzzyMatchCases))]
    public void IsFuzzyMatch_MatchesLegacyOutcome(string? a, string? b, bool expected)
    {
        Assert.Equal(expected, TitleMatcher.IsFuzzyMatch(a!, b!));
    }

    [Theory]
    [InlineData("I swear", 121, null, "I SWEAR – È PIÙ FORTE DI ME", 120, "Kirk Jones")]
    [InlineData("I Swear - VOS", 121, null, "I SWEAR – È PIÙ FORTE DI ME", 120, "Kirk Jones")]
    [InlineData("Il re dei re", 104, "Seong-ho Jang", "IL RE DEI RE – LA PIÙ GRANDE...", 103, "Seongho Jang")]
    [InlineData("IL RE DEI RE – LA PIÙ GRANDE...", 103, "Seongho Jang", "IL RE DEI RE. LA PIÙ GRANDE STORIA MAI RACCONTATA", 104, "Seong-ho Jang")]
    [InlineData("Dune - Parte tre", 151, "Denis Villeneuve", "DUNE: PART THREE (VO)", 150, "Denis Villeneuve")]
    [InlineData("Avengers: Doomsday", 150, "Anthony Russo, Joe Russo", "Avengers", 148, "Joe Russo")]
    [InlineData("Succederà questa notte", null, null, "Succedera Questa Notte", null, null)]
    public void AreSameFilm_TheSameFilmWithASubtitle(string a, int? durationA, string? directorA, string b, int? durationB, string? directorB)
    {
        Assert.True(TitleMatcher.AreSameFilm(a, durationA, directorA, b, durationB, directorB));
        Assert.True(TitleMatcher.AreSameFilm(b, durationB, directorB, a, durationA, directorA));
    }

    [Theory]
    [InlineData("Dune", 155, "Denis Villeneuve", "Dune - Parte due", 166, "Denis Villeneuve")]
    [InlineData("Dune", 155, null, "Dune - Parte due", 166, null)]
    [InlineData("Avatar", 162, "James Cameron", "Avatar - La via dell'acqua", 162, "Altro Regista")]
    [InlineData("I swear", null, null, "I SWEAR – È PIÙ FORTE DI ME", 120, "Kirk Jones")]
    [InlineData("I swear", 121, null, "I SWEAR – È PIÙ FORTE DI ME", null, null)]
    [InlineData("Up: Altro", 96, null, "Up", 96, null)]
    [InlineData("Dune", 155, null, "Barbie", 155, null)]
    public void AreSameFilm_OtherFilms(string a, int? durationA, string? directorA, string b, int? durationB, string? directorB)
    {
        Assert.False(TitleMatcher.AreSameFilm(a, durationA, directorA, b, durationB, directorB));
        Assert.False(TitleMatcher.AreSameFilm(b, durationB, directorB, a, durationA, directorA));
    }

    // Not in the legacy code: the cases are written here, as for AreSameFilm.
    [Theory]
    [InlineData("I swear", 1100100, "I Swear - È più forte di me", 1100100)]
    [InlineData("I swear", 1100100, "I SWEAR – È PIÙ FORTE DI ME (VOS)", 1100100)]
    [InlineData("Avengers: Doomsday", 1003596, "Avengers", 1003596)]
    public void AreSameCatalogueFilm_OneIdAndOneFirstPart(string a, int? idA, string b, int? idB)
    {
        Assert.True(TitleMatcher.AreSameCatalogueFilm(a, idA, b, idB));
        Assert.True(TitleMatcher.AreSameCatalogueFilm(b, idB, a, idA));
    }

    [Theory]
    [InlineData("Dune", 438631, "Dune - Parte due", 693134)]
    [InlineData("I swear", 1100100, "Giurato", 1100100)]
    [InlineData("I swear", null, "I Swear - È più forte di me", null)]
    [InlineData("I swear", 1100100, "I Swear - È più forte di me", null)]
    [InlineData("Up", 14160, "Up: Altro", 14160)]
    public void AreSameCatalogueFilm_OtherFilms(string a, int? idA, string b, int? idB)
    {
        Assert.False(TitleMatcher.AreSameCatalogueFilm(a, idA, b, idB));
        Assert.False(TitleMatcher.AreSameCatalogueFilm(b, idB, a, idA));
    }

    [Fact]
    public void AreEqual_IdenticalStrings_Match()
    {
        Assert.True(TitleMatcher.AreEqual("Dune", "Dune"));
    }

    [Fact]
    public void AreEqual_CaseInsensitive_Match()
    {
        Assert.True(TitleMatcher.AreEqual("DUNE", "dune"));
    }

    [Fact]
    public void AreEqual_MatchesAfterNormalization()
    {
        Assert.True(TitleMatcher.AreEqual("Dune (2021)", "Dune"));
    }

    [Fact]
    public void AreEqual_CompletelyDifferentTitles_NoMatch()
    {
        Assert.False(TitleMatcher.AreEqual("Dune", "Barbie"));
    }

    [Fact]
    public void IsFuzzyMatch_IdenticalStrings_Match()
    {
        Assert.True(TitleMatcher.IsFuzzyMatch("Dune", "Dune"));
    }

    [Fact]
    public void IsFuzzyMatch_CaseInsensitive_Match()
    {
        Assert.True(TitleMatcher.IsFuzzyMatch("DUNE", "dune"));
    }

    [Fact]
    public void IsFuzzyMatch_MatchesAfterNormalization()
    {
        Assert.True(TitleMatcher.IsFuzzyMatch("Dune (2021)", "Dune"));
    }

    [Fact]
    public void IsFuzzyMatch_Substring_Match()
    {
        Assert.True(TitleMatcher.IsFuzzyMatch("Dune", "Dune Part Two"));
    }

    [Fact]
    public void IsFuzzyMatch_SmallTypo_Matches()
    {
        Assert.True(TitleMatcher.IsFuzzyMatch("Oppenheimer", "Openheimer"));
    }

    [Fact]
    public void IsFuzzyMatch_CompletelyDifferentTitles_NoMatch()
    {
        Assert.False(TitleMatcher.IsFuzzyMatch("Oppenheimer", "Barbie"));
    }

    [Fact]
    public void IsFuzzyMatch_ShortDifferentTitles_NoMatch()
    {
        // distance("dune", "ring") is 3, above max(2, 6 // 4).
        Assert.False(TitleMatcher.IsFuzzyMatch("Dune", "Ring"));
    }

    [Fact]
    public void IsFuzzyMatch_IsSymmetric()
    {
        Assert.Equal(TitleMatcher.IsFuzzyMatch("Oppenheimer", "Openheimer"), TitleMatcher.IsFuzzyMatch("Openheimer", "Oppenheimer"));
    }

    [Fact]
    public void IsFuzzyMatch_BothEmpty_Match()
    {
        Assert.True(TitleMatcher.IsFuzzyMatch(string.Empty, string.Empty));
    }
}
