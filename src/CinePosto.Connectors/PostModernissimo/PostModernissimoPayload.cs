using System.Net;
using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using System.Text.Json;
using System.Text.RegularExpressions;
using CinePosto.Connectors.Pages;
using static CinePosto.Connectors.LegacyJson;

namespace CinePosto.Connectors.PostModernissimo;

/// <summary>A film in the data of a page: its texts, its details and its showings, all as the website writes them.</summary>
internal sealed record PayloadFilm(string Title, string Slug, string? Permalink, string? Synopsis, JsonElement Details, IReadOnlyList<PayloadShow> Shows);

/// <summary>One start of a film. <paramref name="Date"/> is written as <c>20260922</c>.</summary>
internal sealed record PayloadShow(string Date, string Time, bool IsOffProgramme);

/// <summary>
/// Reads the films from the data that the website (made with Next.js) puts in its pages as text inside
/// <c>self.__next_f.push([1,"..."])</c>. Port of the parser of the Python project.
/// </summary>
/// <remarks>
/// The text is not JSON as a whole, so the films are found with a pattern and the parts that are JSON (details and showings)
/// are cut out by counting their brackets, within the same limits as in the Python code.
/// Deviation from the Python code: a synopsis written as a reference to a text of the data (<c>"content":"$24"</c>) is read
/// from that text, and a synopsis written in HTML is turned into plain text.
/// </remarks>
internal static partial class PostModernissimoPayload
{
    private const string NextRecord = "{\"id\":";
    private const string FilmsRoute = "/films/";

    // Pages under this route do not exist any more, but the data still name them for the showings of a festival.
    private const string ExtraRoute = "/extra/";

    // Beyond these distances from the start of a film, what is found belongs to another one.
    private const int ContentWindow = 3000;
    private const int DetailsWindow = 3000;
    private const int DetailsLimit = 5000;
    private const int ShowsWindow = 5000;
    private const int ShowsLimit = 20000;
    private const int RecordLimit = 20000;
    private const int FallbackWindow = 3000;

    private const int MinimumSynopsis = 40;

    /// <summary>The films that have showings, in the order of the page. Those that the page repeats are put together.</summary>
    public static IReadOnlyList<PayloadFilm> ReadFilms(string pageHtml)
    {
        string text = ReadText(pageHtml);
        Dictionary<string, string> texts = ReadTexts(pageHtml);
        List<string> order = [];
        Dictionary<string, PayloadFilm> films = new(StringComparer.Ordinal);
        foreach (Match match in FilmStart().Matches(text))
        {
            string slug = match.Groups["slug"].Value;
            string? permalink = match.Groups["permalink"].Value;
            if (match.Groups["title"].Length == 0 || permalink.Contains("/eventi/", StringComparison.Ordinal))
            {
                continue;
            }

            if (permalink.Contains(ExtraRoute, StringComparison.Ordinal))
            {
                permalink = ResolveFilmPermalink(text, match.Index, slug);
            }

            PayloadFilm film = new(
                match.Groups["title"].Value, slug, permalink, ReadSynopsis(text, match.Index, texts), ReadDetails(text, match.Index), ReadShows(text, match.Index));
            if (films.TryGetValue(slug, out PayloadFilm? known))
            {
                films[slug] = known with
                {
                    Permalink = known.Permalink ?? film.Permalink,
                    Synopsis = SynopsisReader.Fuller(known.Synopsis, film.Synopsis),
                    Details = IsTruthy(known.Details) ? known.Details : film.Details,
                    Shows = [.. known.Shows.Concat(film.Shows).DistinctBy(show => (show.Date, show.Time))],
                };
            }
            else
            {
                order.Add(slug);
                films[slug] = film;
            }
        }

        return [.. order.Select(slug => films[slug]).Where(film => film.Shows.Count > 0)];
    }

    /// <summary>The synopsis of one film in the data of its own page, which can name other films too.</summary>
    public static string? ReadSynopsisOf(string pageHtml, string slug)
    {
        string text = ReadText(pageHtml);
        Match? film = FilmStart().Matches(text).FirstOrDefault(match => string.Equals(match.Groups["slug"].Value, slug, StringComparison.Ordinal));
        return film is null ? null : ReadSynopsis(text, film.Index, ReadTexts(pageHtml));
    }

    /// <summary>Reads a text written with JSON and HTML escapes: <c>&</c> first, and then <c>&amp;amp;</c>.</summary>
    public static string Decode(string text) =>
        WebUtility.HtmlDecode(UnicodeEscape().Replace(text, match => ((char)Convert.ToUInt16(match.Groups[1].Value, 16)).ToString()));

    // The longest piece of data is the one with the films.
    private static string ReadText(string pageHtml) =>
        (DataPush().Matches(pageHtml).Select(match => match.Groups[1].Value).MaxBy(text => text.Length) ?? string.Empty)
            .Replace("\\\"", "\"", StringComparison.Ordinal)
            .Replace("\\\\", "\\", StringComparison.Ordinal);

    // The texts that the data name by their id, written as "24:T407," and then 0x407 bytes of text, one after the other.
    // A part of the data that cannot be read gives no text.
    private static Dictionary<string, string> ReadTexts(string pageHtml)
    {
        StringBuilder data = new();
        foreach (Match push in DataPush().Matches(pageHtml))
        {
            try
            {
                data.Append(JsonSerializer.Deserialize<string>($"\"{push.Groups[1].Value}\""));
            }
            catch (JsonException)
            {
                // Not read.
            }
        }

        string all = data.ToString();
        Dictionary<string, string> texts = new(StringComparer.Ordinal);
        foreach (Match first in FirstText().Matches(all))
        {
            for (Match header = first; header.Success; header = NextText().Match(all, header.Index + header.Length + texts[header.Groups["id"].Value].Length))
            {
                int start = header.Index + header.Length;
                int bytes = Convert.ToInt32(header.Groups["bytes"].Value, 16);
                texts[header.Groups["id"].Value] = all[start..(start + CharsOf(all, start, bytes))];
            }
        }

        return texts;
    }

    // The number of characters from start that are written with the given number of UTF-8 bytes.
    private static int CharsOf(string text, int start, int bytes)
    {
        int i = start;
        while (i < text.Length && bytes > 0)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                bytes -= 4;
                i += 2;
                continue;
            }

            bytes -= c <= 0x7F ? 1 : c <= 0x7FF ? 2 : 3;
            i++;
        }

        return i - start;
    }

    /// <summary>A synopsis written in HTML as plain text: the paragraphs are joined by a space. Other texts stay as they are.</summary>
    internal static string PlainText(string text)
    {
        if (!HtmlTag().IsMatch(text))
        {
            return text;
        }

        using IDocument document = new HtmlParser().ParseDocument(BlockEnd().Replace(text, " "));
        return Whitespace().Replace(document.Body?.TextContent ?? string.Empty, " ").Trim();
    }

    // The page of the film is named inside the same record. A bracket in a synopsis can end the record too early: then a
    // fixed distance is searched, as a last resort.
    private static string? ResolveFilmPermalink(string text, int start, string slug)
    {
        int fallbackEnd = Math.Min(text.Length, start + FallbackWindow);
        int end = EndOf(text, start, '{', '}', RecordLimit);
        return FirstFilmPermalink(text, start, end, slug) ?? (end >= fallbackEnd ? null : FirstFilmPermalink(text, start, fallbackEnd, slug));
    }

    private static string? FirstFilmPermalink(string text, int start, int end, string slug) =>
        Permalink().Matches(text[start..end]).Select(match => match.Groups[1].Value)
            .FirstOrDefault(link => link.Contains(FilmsRoute, StringComparison.Ordinal) && string.Equals(link.TrimEnd('/').Split('/')[^1], slug, StringComparison.Ordinal));

    // The first "content" that is a synopsis: the website writes prices and short notes in the same field.
    private static string? ReadSynopsis(string text, int start, Dictionary<string, string> texts)
    {
        int nextRecord = text.IndexOf(NextRecord, start + 1, StringComparison.Ordinal);
        foreach (Match match in Content().Matches(text[start..Math.Min(text.Length, start + ContentWindow)]))
        {
            if (nextRecord >= 0 && nextRecord < start + match.Index)
            {
                return null;
            }

            string value = match.Groups[1].Value;
            try
            {
                value = JsonSerializer.Deserialize<string>($"\"{value}\"") ?? value;
            }
            catch (JsonException)
            {
                // Kept as it is written.
            }

            if (TextReference().Match(value) is { Success: true } reference)
            {
                value = texts.GetValueOrDefault(reference.Groups[1].Value) ?? value;
            }

            value = PlainText(value);

            if (value.Trim().Length >= MinimumSynopsis && value.Any(char.IsLetter))
            {
                return value;
            }
        }

        return null;
    }

    private static JsonElement ReadDetails(string text, int start)
    {
        int index = text.IndexOf("\"details\":{", start, StringComparison.Ordinal);
        return index < 0 || index - start > DetailsWindow ? default : ReadJson(text, text.IndexOf('{', index), '{', '}', DetailsLimit);
    }

    private static List<PayloadShow> ReadShows(string text, int start)
    {
        int index = text.IndexOf("\"shows\":[", start, StringComparison.Ordinal);
        int nextRecord = text.IndexOf(NextRecord, start + 1, StringComparison.Ordinal);
        if (index < 0 || index - start > ShowsWindow || (nextRecord >= 0 && nextRecord < index))
        {
            // A record without showings of its own must not take those of the next film.
            return [];
        }

        JsonElement shows = ReadJson(text, text.IndexOf('[', index), '[', ']', ShowsLimit);
        return shows.ValueKind != JsonValueKind.Array
            ? []
            :
            [
                .. shows.EnumerateArray().Where(show => show.ValueKind == JsonValueKind.Object).Select(show => new PayloadShow(
                    TextOf(show, "date") ?? string.Empty,
                    TextOf(show, "orario") ?? string.Empty,
                    string.Equals(TextOf(show, "opzioni"), "noprog", StringComparison.Ordinal))),
            ];
    }

    /// <summary>A property written as a text or as a number, or <see langword="null"/>.</summary>
    internal static string? TextOf(JsonElement item, string name)
    {
        JsonElement value = item.ValueKind == JsonValueKind.Object ? Property(item, name) : default;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    private static JsonElement ReadJson(string text, int start, char open, char close, int limit)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text[start..EndOf(text, start, open, close, limit)]);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return default;
        }
    }

    // Just after the bracket that closes the one at the start, or the limit when there is none. Brackets inside a text are
    // counted too, as in the Python code.
    private static int EndOf(string text, int start, char open, char close, int limit)
    {
        int end = Math.Min(text.Length, start + limit);
        int depth = 0;
        for (int i = start; i < end; i++)
        {
            if (text[i] == open)
            {
                depth++;
            }
            else if (text[i] == close && --depth == 0)
            {
                return i + 1;
            }
        }

        return end;
    }

    // Original Python: re.compile(r'self\.__next_f\.push\(\[1,"(.*?)"\]\)', re.DOTALL)
    [GeneratedRegex("self\\.__next_f\\.push\\(\\[1,\"(.*?)\"\\]\\)", RegexOptions.Singleline)]
    private static partial Regex DataPush();

    // Original Python: re.compile(r'\{"id":(\d+),"title":"([^"]*)","slug":"([^"]+)","permalink":"([^"]+)"')
    [GeneratedRegex("\\{\"id\":[0-9]+,\"title\":\"(?<title>[^\"]*)\",\"slug\":\"(?<slug>[^\"]+)\",\"permalink\":\"(?<permalink>[^\"]+)\"")]
    private static partial Regex FilmStart();

    // Original Python: re.compile(r'"permalink":"([^"]+)"')
    [GeneratedRegex("\"permalink\":\"([^\"]+)\"")]
    private static partial Regex Permalink();

    // Original Python: re.compile(r'"content":"((?:[^"\\]|\\.)*)"')
    [GeneratedRegex("\"content\":\"((?:[^\"\\\\]|\\\\.)*)\"")]
    private static partial Regex Content();

    [GeneratedRegex(@"\\u([0-9a-fA-F]{4})")]
    private static partial Regex UnicodeEscape();

    // A value that is only a reference to a text of the data, such as "$24". "$$" starts a value that is not one.
    [GeneratedRegex("^\\$([0-9a-f]+)$")]
    private static partial Regex TextReference();

    // The first of the texts of a row: it starts a line of the data.
    [GeneratedRegex("(?:^|\n)(?<id>[0-9a-f]+):T(?<bytes>[0-9a-f]+),")]
    private static partial Regex FirstText();

    // A text just after another one.
    [GeneratedRegex("\\G(?<id>[0-9a-f]+):T(?<bytes>[0-9a-f]+),")]
    private static partial Regex NextText();

    [GeneratedRegex("</?[a-zA-Z][^>]*>")]
    private static partial Regex HtmlTag();

    // The end of a paragraph or a line, which becomes a space between two words.
    [GeneratedRegex(@"</(?:p|div|li|blockquote|h[1-6])\s*>|<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
