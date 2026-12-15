using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace CinePosto.Connectors.Pages;

/// <summary>Reading of text from a parsed page, as the Python connectors do with Beautiful Soup.</summary>
internal static partial class HtmlText
{
    /// <summary>Python: <c>get_text(" ", strip=True)</c>. The pieces of text inside an element, trimmed and joined by a space.</summary>
    public static string Of(IElement element) => string.Join(' ', Pieces(element));

    /// <summary>
    /// Python: <c>get_text("\n", strip=True).splitlines()</c>. The lines of the text inside an element: one per piece of
    /// text, and more when a piece has line breaks.
    /// </summary>
    public static IReadOnlyList<string> Lines(IElement element) =>
        LineBreak().Split(string.Join('\n', Pieces(element)));

    /// <summary>The value of an attribute, or <see langword="null"/> when it is missing or empty.</summary>
    public static string? Attribute(IElement element, string name) =>
        element.GetAttribute(name) is { Length: > 0 } value ? value : null;

    private static IEnumerable<string> Pieces(IElement element) =>
        element.Descendants<IText>()
            .Where(text => text.ParentElement?.LocalName is not ("script" or "style" or "template"))
            .Select(text => text.Data.Trim())
            .Where(text => text.Length > 0);

    // Python: the line boundaries of str.splitlines.
    [GeneratedRegex("\r\n|[\n\r\v\f\x1c-\x1e\x85\u2028\u2029]")]
    private static partial Regex LineBreak();
}
