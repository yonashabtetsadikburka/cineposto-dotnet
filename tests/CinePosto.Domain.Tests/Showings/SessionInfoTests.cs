using CinePosto.Domain.Showings;

namespace CinePosto.Domain.Tests.Showings;

// New behaviour, not a port. The inputs are the forms each source writes (see the golden fixtures of the connectors).
public class SessionInfoTests
{
    [Theory]
    // The Space: language and room in their own fields, format among the attributes.
    [InlineData("ITALIANO", "Sala 4", new[] { "ITALIANO", "2D" }, "ITA", "2D", "Sala 4")]
    [InlineData("LINGUA ORIGINALE", "Sala 10", new[] { "LINGUA ORIGINALE", "2D" }, "VO", "2D", "Sala 10")]
    [InlineData("ITALIANO", "Sala 6", new[] { "ANTEPRIMA", "EXTRA", "ITALIANO", "3D" }, "ITA", "3D", "Sala 6")]
    // UCI: the screen is named after the format, so it is a format and not a room.
    [InlineData("ITA", "2D", new string[0], "ITA", "2D", null)]
    [InlineData("ENG", "2D", new string[0], "VO", "2D", null)]
    [InlineData("ITA", "Sala Energia", new[] { "3D" }, "ITA", "3D", "Sala Energia")]
    // Clarici: only the language.
    [InlineData("VOST", null, new string[0], "VO", null, null)]
    [InlineData("ITA", null, new string[0], "ITA", null, null)]
    public void From_ReadsWhatEachSourceWrites(string? language, string? screen, string[] attributes, string? expectedLanguage, string? expectedFormat, string? expectedRoom)
    {
        Assert.Equal(new SessionInfo(expectedLanguage, expectedFormat, expectedRoom), SessionInfo.From(language, screen, attributes));
    }

    [Fact]
    public void From_TakesTheLanguageFromTheAttributesWhenTheFieldSaysNothing()
    {
        Assert.Equal(SessionInfo.Original, SessionInfo.From(null, null, ["EXTRA", "LINGUA ORIGINALE"]).Language);
        Assert.Equal(SessionInfo.Italian, SessionInfo.From("  ", null, ["italiano"]).Language);
    }

    [Theory]
    [InlineData("Deutsch", "IMAX", new[] { "4DX", "Dolby Atmos" })]
    [InlineData(null, "", new string[0])]
    [InlineData(null, null, null)]
    public void From_LeavesUnknownValuesEmpty(string? language, string? screen, string[]? attributes)
    {
        Assert.Equal(new SessionInfo(null, null, null), SessionInfo.From(language, screen, attributes));
    }

    [Fact]
    public void From_WritesTheRoomWithSingleSpaces()
    {
        Assert.Equal("Sala 2", SessionInfo.From(null, "  Sala   2 ", null).Room);
    }
}
