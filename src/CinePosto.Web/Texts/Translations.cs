using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CinePosto.Web.Texts;

/// <summary>
/// The user-facing texts, read once from <c>i18n/it.json</c> and <c>i18n/en.json</c> in the web root: the same files the
/// scripts of the pages read, so a text is written in one place only.
/// </summary>
public sealed class Translations
{
    /// <summary>The supported languages. Italian is the default.</summary>
    public static readonly IReadOnlyList<string> Languages = ["it", "en"];

    public const string DefaultLanguage = "it";

    private readonly Dictionary<string, Translator> _byLanguage;

    private Translations(Dictionary<string, Translator> byLanguage) => _byLanguage = byLanguage;

    /// <summary>Reads the files of every language from <c>{webRoot}/i18n</c>.</summary>
    public static Translations Load(string webRoot)
    {
        Dictionary<string, IReadOnlyDictionary<string, string>> messages = Languages.ToDictionary(
            language => language,
            language => (IReadOnlyDictionary<string, string>)Read(Path.Combine(webRoot, "i18n", $"{language}.json")));
        IReadOnlyDictionary<string, string> fallback = messages[DefaultLanguage];
        return new Translations(Languages.ToDictionary(
            language => language,
            language => new Translator(language, messages[language], language == DefaultLanguage ? null : fallback)));
    }

    /// <summary>The translator of a supported language, else of Italian.</summary>
    public Translator For(string? language) =>
        language is not null && _byLanguage.TryGetValue(language, out Translator? translator) ? translator : _byLanguage[DefaultLanguage];

    private static Dictionary<string, string> Read(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidDataException($"{path} is not a JSON object of texts.");
    }
}

/// <summary>
/// Translates keys of one language, with the rules of <c>web/js/i18n.js</c>: <c>{name}</c> placeholders, plural keys
/// (<c>key_one</c>, <c>key_other</c>) chosen by a numeric <c>count</c>, a missing key taken from Italian, and the key
/// itself when no language has it, so that a missing text is visible.
/// </summary>
public sealed partial class Translator(string language, IReadOnlyDictionary<string, string> messages, IReadOnlyDictionary<string, string>? fallback)
{
    /// <summary>The language code, such as <c>it</c>.</summary>
    public string Language { get; } = language;

    /// <summary>The text of a key without parameters.</summary>
    public string this[string key] => Format(key);

    /// <summary>The text of a key with its placeholders filled. A placeholder without a value stays as it is.</summary>
    public string Format(string key, params (string Name, object Value)[] parameters)
    {
        int? count = null;
        foreach ((string name, object value) in parameters)
        {
            if (name == "count" && value is int number)
            {
                count = number;
            }
        }

        string text = Find(messages, key, count) ?? (fallback is null ? null : Find(fallback, key, count)) ?? key;
        if (parameters.Length == 0)
        {
            return text;
        }

        return Placeholder().Replace(text, match =>
        {
            string name = match.Groups[1].Value;
            foreach ((string parameter, object value) in parameters)
            {
                if (parameter == name)
                {
                    return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
                }
            }

            return match.Value;
        });
    }

    // Italian and English have the same two plural forms for whole numbers: "one" for 1, "other" for any other number.
    private static string? Find(IReadOnlyDictionary<string, string> source, string key, int? count)
    {
        if (count is int n)
        {
            string category = n == 1 ? "one" : "other";
            if (source.TryGetValue($"{key}_{category}", out string? plural) || source.TryGetValue($"{key}_other", out plural))
            {
                return plural;
            }
        }

        return source.TryGetValue(key, out string? text) ? text : null;
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();
}
