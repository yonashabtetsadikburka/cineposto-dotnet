using System.Globalization;
using System.Text.RegularExpressions;

namespace CinePosto.Connectors.Pages;

/// <summary>Reads the ISO starts of the sources in the time of Rome, as the Python connectors do.</summary>
internal static partial class RomeTime
{
    private static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

    /// <summary>
    /// Python: <c>datetime.fromisoformat(text.replace("Z", "+00:00"))</c>, then <c>astimezone(Europe/Rome)</c>; a start
    /// without offset is already the time of Rome. Covers the forms that the sources write, such as
    /// <c>2026-12-13T16:00:00.000000Z</c>, <c>2026-09-25T18:00:00</c> and <c>2026-09-27</c>. Null when the text is not one.
    /// </summary>
    public static DateTimeOffset? FromIso(string text)
    {
        Match match = IsoStart().Match(text.Replace("Z", "+00:00", StringComparison.Ordinal));
        if (!match.Success)
        {
            return null;
        }

        try
        {
            DateTime wall = new(Number(match, 1), Number(match, 2), Number(match, 3), Number(match, 4), Number(match, 5), Number(match, 6), DateTimeKind.Unspecified);
            if (!match.Groups[7].Success)
            {
                return new DateTimeOffset(wall, Rome.GetUtcOffset(wall));
            }

            TimeSpan offset = new(Number(match, 9), Number(match, 10), 0);
            return TimeZoneInfo.ConvertTime(new DateTimeOffset(wall, match.Groups[8].Value == "-" ? -offset : offset), Rome);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static int Number(Match match, int group) =>
        match.Groups[group].Success ? int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture) : 0;

    [GeneratedRegex(@"^([0-9]{4})-([0-9]{2})-([0-9]{2})(?:.([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:[.,][0-9]+)?)?(([+-])([0-9]{2}):?([0-9]{2}))?)?$")]
    private static partial Regex IsoStart();
}
