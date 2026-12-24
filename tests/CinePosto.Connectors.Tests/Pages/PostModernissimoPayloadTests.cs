using System.Text;
using CinePosto.Connectors.PostModernissimo;

namespace CinePosto.Connectors.Tests.Pages;

/// <summary>
/// The synopses in the data of the pages of PostModernissimo, written in HTML or as a reference to a text of the data.
/// Deviation from the Python code, which keeps both as they are written: the texts here are invented, not legacy values.
/// </summary>
public sealed class PostModernissimoPayloadTests
{
    private const string Shows = ""","shows":[{"date":"20260922","orario":"21:00"}]}""";

    [Fact]
    public void ReadFilms_TurnsASynopsisInHtmlIntoPlainText()
    {
        string page = Push("[" + Film("uno", "<p><strong><em>Uno</em></strong><em>. Il primo paragrafo, inventato per i test, è qui. </em></p><p>Il secondo&nbsp;paragrafo<br>va a capo.</p>") + Shows + "]");

        PayloadFilm film = Assert.Single(PostModernissimoPayload.ReadFilms(page));

        Assert.Equal("Uno. Il primo paragrafo, inventato per i test, è qui. Il secondo paragrafo va a capo.", film.Synopsis);
    }

    [Fact]
    public void ReadFilms_ReadsASynopsisFromTheTextItRefersTo()
    {
        const string synopsis = "<p><em>Due</em>. Una trama inventata per i test, con l’apostrofo curvo e un’emoji 🎬 che contano più byte.</p>";
        string page = Push("[" + Film("due", "$2a") + Shows + "]"
            + "\n29:T5,abcde2a:T" + Encoding.UTF8.GetByteCount(synopsis).ToString("x") + "," + synopsis + "2b:[\"$\",\"div\",null,{}]\n");

        PayloadFilm film = Assert.Single(PostModernissimoPayload.ReadFilms(page));

        Assert.Equal("Due. Una trama inventata per i test, con l’apostrofo curvo e un’emoji 🎬 che contano più byte.", film.Synopsis);
    }

    [Fact]
    public void ReadFilms_WhenTheTextOfAReferenceIsMissing_GivesNoSynopsis()
    {
        string page = Push("[" + Film("tre", "$7") + Shows + "]");

        Assert.Null(Assert.Single(PostModernissimoPayload.ReadFilms(page)).Synopsis);
    }

    [Fact]
    public void ReadSynopsisOf_PrefersTheTextOfTheReference_ToTheCutDescriptionOfTheHead()
    {
        const string synopsis = "<p>Quattro. La trama intera, inventata per i test, che il sito non scrive accanto al film.</p>";
        string page = Push("[" + Film("quattro", "$24") + ""","created_at":"2026-11-27"},{"name":"description","content":"Quattro. La trama intera, inventata per i test, che il sito..."}]"""
            + "\n24:T" + Encoding.UTF8.GetByteCount(synopsis).ToString("x") + "," + synopsis);

        Assert.Equal("Quattro. La trama intera, inventata per i test, che il sito non scrive accanto al film.", PostModernissimoPayload.ReadSynopsisOf(page, "quattro"));
    }

    [Theory]
    [InlineData("Una trama senza tag, scritta su\ndue righe.")]
    [InlineData("Prezzo < 5 euro e 3 > 2: nessun tag.")]
    public void PlainText_LeavesATextWithoutTagsAsItIs(string text) =>
        Assert.Equal(text, PostModernissimoPayload.PlainText(text));

    private static string Film(string slug, string content) =>
        $$"""{"id":1,"title":"{{slug}}","slug":"{{slug}}","permalink":"https://www.postmodernissimo.com/films/{{slug}}","content":"{{Json(content)}}" """.TrimEnd();

    // The data are written by the website inside a JavaScript text, with the brackets of HTML as \u003c and \u003e.
    private static string Push(string data) => $"<script>self.__next_f.push([1,\"{Json(data)}\"])</script>";

    private static string Json(string text) => text
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal)
        .Replace("<", "\\u003c", StringComparison.Ordinal)
        .Replace(">", "\\u003e", StringComparison.Ordinal);
}
