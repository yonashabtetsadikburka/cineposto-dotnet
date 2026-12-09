using System.Globalization;
using System.Text;

namespace CinePosto.Domain.Text;

/// <summary>
/// Builds the part of a web address that names a film, such as <c>la-mappa-di-vetro</c>. It is new code, not a port:
/// the legacy project had no film pages with their own address.
/// </summary>
public static class Slug
{
    /// <summary>Longest slug that <see cref="From"/> returns. A suffix such as <c>-2</c> may follow it.</summary>
    public const int MaxLength = 80;

    /// <summary>The slug of a text with no letter or digit that can be written in an address.</summary>
    public const string Fallback = "film";

    // Letters that are not a base letter plus an accent, so removing the accents leaves them as they are.
    private static readonly Dictionary<char, string> Spelled = new()
    {
        ['ß'] = "ss",
        ['æ'] = "ae",
        ['œ'] = "oe",
        ['ø'] = "o",
        ['đ'] = "d",
        ['ð'] = "d",
        ['ł'] = "l",
        ['þ'] = "th",
        ['ı'] = "i",
    };

    /// <summary>
    /// Lowercase ASCII letters and digits separated by single dashes, without accents. Anything else (spaces,
    /// punctuation, apostrophes, other scripts) separates words. Long texts are cut at a dash, at most
    /// <see cref="MaxLength"/> characters. A text with nothing left gives <see cref="Fallback"/>.
    /// </summary>
    public static string From(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Fallback;
        }

        StringBuilder builder = new(text.Length);
        bool pendingDash = false;
        foreach (char raw in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(raw) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            char c = char.ToLowerInvariant(raw);
            string? part = c is (>= 'a' and <= 'z') or (>= '0' and <= '9') ? c.ToString()
                : Spelled.TryGetValue(c, out string? spelled) ? spelled
                : null;
            if (part is null)
            {
                pendingDash = builder.Length > 0;
                continue;
            }

            if (pendingDash)
            {
                builder.Append('-');
                pendingDash = false;
            }

            builder.Append(part);
        }

        string slug = builder.ToString();
        if (slug.Length > MaxLength)
        {
            int cut = slug.LastIndexOf('-', MaxLength);
            slug = cut > 0 ? slug[..cut] : slug[..MaxLength];
        }

        return slug.Length == 0 ? Fallback : slug;
    }

    /// <summary>The slug with the given number of its copy: <c>2</c> gives <c>base-2</c>. Number 1 is the slug itself.</summary>
    public static string WithNumber(string slug, int number)
    {
        ArgumentException.ThrowIfNullOrEmpty(slug);
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        return number == 1 ? slug : string.Create(CultureInfo.InvariantCulture, $"{slug}-{number}");
    }
}
