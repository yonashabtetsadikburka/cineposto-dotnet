using System.Text.Json;

namespace CinePosto.Scraper.Fixtures;

/// <summary>
/// The saved pages of the cinemas that are read from their website: <c>params.json</c> lists them in <c>pages</c>, each with
/// its address (<c>url</c>), its <c>status</c> and the file that holds its <c>body</c>.
/// </summary>
internal static class PageFixtureCase
{
    /// <summary>Reads the pages by address. Throws <see cref="InvalidOperationException"/> when the folder is not usable.</summary>
    public static Dictionary<string, FixtureResponse> Load(string directory)
    {
        string paramsPath = Path.Combine(directory, "params.json");
        if (!File.Exists(paramsPath))
        {
            throw new InvalidOperationException($"Page fixtures directory '{directory}' does not exist or has no params.json.");
        }

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(paramsPath));
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("pages", out JsonElement pages)
            || pages.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException($"params.json in '{directory}' has no 'pages' list.");
        }

        Dictionary<string, FixtureResponse> responses = new(StringComparer.Ordinal);
        foreach (JsonElement entry in pages.EnumerateArray())
        {
            FixtureResponse response = FixtureEntries.ReadResponse(entry, directory, "A page");
            if (!entry.TryGetProperty("url", out JsonElement url)
                || url.ValueKind != JsonValueKind.String
                || !Uri.TryCreate(url.GetString(), UriKind.Absolute, out Uri? address)
                // On Linux a path such as "/a" is a complete address too, of a file.
                || (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp))
            {
                throw new InvalidOperationException($"params.json in '{directory}' has a page without a complete 'url'.");
            }

            if (!responses.TryAdd(address.AbsoluteUri, response))
            {
                throw new InvalidOperationException($"params.json in '{directory}' has two pages for '{address.AbsoluteUri}'.");
            }
        }

        return responses;
    }
}
