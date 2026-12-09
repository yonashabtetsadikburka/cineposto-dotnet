using System.Text.RegularExpressions;

namespace CinePosto.Domain.Showings;

/// <summary>
/// What a showing says about itself, in the few words the pages show: the language (<c>ITA</c> or <c>VO</c>), the format
/// (<c>2D</c> or <c>3D</c>) and the room. Each source writes them its own way (The Space: "ITALIANO", "LINGUA ORIGINALE",
/// "Sala 4"; UCI: "ITA", "ENG", a screen named "2D"; Clarici: "ITA" or "VOST"). A value that is missing or not
/// recognised is <see langword="null"/>, so a page shows no label rather than a wrong one.
/// </summary>
/// <remarks>New code, not a port: the legacy project did not read these values back.</remarks>
public sealed partial record SessionInfo(string? Language, string? Format, string? Room)
{
    /// <summary>The language of a showing in Italian.</summary>
    public const string Italian = "ITA";

    /// <summary>The original language of the film, usually with Italian subtitles.</summary>
    public const string Original = "VO";

    private static readonly Dictionary<string, string> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ITA"] = Italian,
        ["ITALIANO"] = Italian,
        ["VO"] = Original,
        ["VOS"] = Original,
        ["VOST"] = Original,
        ["ENG"] = Original,
        ["LINGUA ORIGINALE"] = Original,
        ["VERSIONE ORIGINALE"] = Original,
    };

    /// <summary>
    /// Reads the language from the language field first, then from the attributes; the format from the attributes,
    /// then from the screen; the room from the screen, when it names one ("Sala 4").
    /// </summary>
    public static SessionInfo From(string? language, string? screen, IEnumerable<string>? attributes)
    {
        List<string> values = attributes?.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).ToList() ?? [];
        string? code = Code(language) ?? values.Select(Code).FirstOrDefault(c => c is not null);

        string? format = values.Append(screen?.Trim() ?? string.Empty)
            .Select(v => FormatPattern().Match(v))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value.ToUpperInvariant())
            .FirstOrDefault();

        string? room = screen is not null && RoomPattern().IsMatch(screen) ? CollapseSpaces(screen) : null;
        return new SessionInfo(code, format, room);
    }

    private static string? Code(string? value) =>
        value is not null && Languages.TryGetValue(value.Trim(), out string? code) ? code : null;

    private static string CollapseSpaces(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"\A(2D|3D)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FormatPattern();

    [GeneratedRegex(@"\A\s*sala\s+\S", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RoomPattern();
}
