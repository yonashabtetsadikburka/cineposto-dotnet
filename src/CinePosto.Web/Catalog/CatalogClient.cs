using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Caching.Memory;

namespace CinePosto.Web.Catalog;

/// <summary>A cinema as the pages need it: what the header and the page title show.</summary>
public sealed record CinemaSummary(string Slug, string Name, string City);

/// <summary>A film as the pages need it: what the page title and description show.</summary>
public sealed record FilmSummary(string Slug, string Title, string? Description);

/// <summary>The Api did not answer, or answered with an error: the page cannot know what to show.</summary>
public sealed class CatalogUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Reads the catalog from the public Api. The web app has no other way to the data (AGENTS.md, section 2).</summary>
public sealed class CatalogClient(HttpClient http, IMemoryCache cache)
{
    /// <summary>How long the list of cinemas is kept. It changes only when a cinema is added.</summary>
    public static readonly TimeSpan CinemasLifetime = TimeSpan.FromMinutes(1);

    private const string CinemasKey = "catalog:cinemas";

    /// <summary>Every cinema, ordered by name as the Api sends them.</summary>
    public async Task<IReadOnlyList<CinemaSummary>> GetCinemasAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(CinemasKey, out IReadOnlyList<CinemaSummary>? cached) && cached is not null)
        {
            return cached;
        }

        List<CinemaSummary> cinemas = await GetJsonAsync<List<CinemaSummary>>("api/v1/cinemas", cancellationToken) ?? [];
        cinemas.RemoveAll(c => string.IsNullOrEmpty(c.Slug) || string.IsNullOrEmpty(c.Name));
        cache.Set(CinemasKey, (IReadOnlyList<CinemaSummary>)cinemas, CinemasLifetime);
        return cinemas;
    }

    /// <summary>The film with that slug, or <see langword="null"/> when the Api has none.</summary>
    public async Task<FilmSummary?> GetFilmAsync(string slug, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(slug);
        return await GetJsonAsync<FilmSummary>($"api/v1/films/{Uri.EscapeDataString(slug)}", cancellationToken, notFoundIsNull: true);
    }

    private async Task<T?> GetJsonAsync<T>(string path, CancellationToken cancellationToken, bool notFoundIsNull = false)
        where T : class
    {
        try
        {
            using HttpResponseMessage response = await http.GetAsync(path, cancellationToken);
            if (notFoundIsNull && response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new CatalogUnavailableException($"GET {path} answered {(int)response.StatusCode}.");
            }

            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new CatalogUnavailableException($"GET {path} answered with an empty body.");
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new CatalogUnavailableException($"GET {path} failed.", ex);
        }
    }
}
