using AngleSharp.Dom;

namespace CinePosto.Connectors.SchemaOrg;

/// <summary>Reading of text from a parsed page, as the Python connectors do with Beautiful Soup.</summary>
internal static class HtmlText
{
    /// <summary>Python: <c>get_text(" ", strip=True)</c>. The pieces of text inside an element, trimmed and joined by a space.</summary>
    public static string Of(IElement element) => string.Join(
        ' ',
        element.Descendants<IText>()
            .Where(text => text.ParentElement?.LocalName is not ("script" or "style" or "template"))
            .Select(text => text.Data.Trim())
            .Where(text => text.Length > 0));

    /// <summary>The value of an attribute, or <see langword="null"/> when it is missing or empty.</summary>
    public static string? Attribute(IElement element, string name) =>
        element.GetAttribute(name) is { Length: > 0 } value ? value : null;
}
