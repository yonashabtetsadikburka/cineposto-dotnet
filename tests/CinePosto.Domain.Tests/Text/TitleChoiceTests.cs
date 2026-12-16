using CinePosto.Domain.Text;

namespace CinePosto.Domain.Tests.Text;

public class TitleChoiceTests
{
    [Theory]
    [InlineData("SUCCEDERA QUESTA NOTTE", "Succederà questa notte", "Succederà questa notte")]
    [InlineData("Succedera questa notte", "Succederà questa notte", "Succederà questa notte")]
    [InlineData("IL GATTO DEL FARO", "Il gatto del faro", "Il gatto del faro")]
    [InlineData("Dune Parte Due", "Dune - Parte due", "Dune - Parte due")]
    [InlineData("Avatar - VOS", "Avatar", "Avatar")]
    [InlineData("I SWEAR", "I Swear - È più forte di me", "I SWEAR")]
    [InlineData("Wicked", "Wicked - Parte 2", "Wicked")]
    [InlineData("Inside Out 2", "Inside Out", "Inside Out 2")]
    [InlineData("Nebbia sul Lago", null, "Nebbia sul Lago")]
    [InlineData("Nebbia sul Lago", "   ", "Nebbia sul Lago")]
    [InlineData("!!!", "???", "!!!")]
    public void Displayed_IsTheTitleOfTheCatalogue_OnlyWhenItIsTheSameTitle(string title, string? catalogue, string expected)
    {
        Assert.Equal(expected, TitleChoice.Displayed(title, catalogue));
    }
}
