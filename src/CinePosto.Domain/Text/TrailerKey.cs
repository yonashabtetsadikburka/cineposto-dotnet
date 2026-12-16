using System.Text.RegularExpressions;

namespace CinePosto.Domain.Text;

/// <summary>
/// The id of a YouTube video, as a catalogue gives it for a trailer: 11 letters, digits, <c>-</c> or <c>_</c>. Only such
/// an id is stored and put in the address of the player, so nothing else can reach that address.
/// </summary>
public static partial class TrailerKey
{
    /// <summary>The languages of a trailer that are kept, the first preferred.</summary>
    public static readonly IReadOnlyList<string> Languages = ["it", "en"];

    /// <summary>True for a YouTube video id.</summary>
    public static bool IsValid(string? key) => key is not null && Pattern().IsMatch(key);

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
