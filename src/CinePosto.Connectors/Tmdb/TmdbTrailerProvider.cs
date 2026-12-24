using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CinePosto.Domain.Abstractions;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;
using static CinePosto.Connectors.LegacyJson;

namespace CinePosto.Connectors.Tmdb;

/// <summary>
/// The trailer of a film in TMDB (not in the legacy code): the film is the first usable search result, as for the
/// backdrop (<see cref="TmdbBackdropProvider"/>), and its trailer is a YouTube video of its list of videos.
/// </summary>
/// <remarks>
/// Only a video on YouTube with a valid id (<see cref="TrailerKey"/>) is kept: an Italian one before an English one, a
/// trailer before a teaser, an official one before the others, then the order of the list. The video itself is never
/// fetched: the page loads it from YouTube when the visitor asks for it. The synopsis of the film (<c>overview</c>) comes
/// from the same search result, in the language of the search (Italian): no other request is made for it.
/// </remarks>
public sealed class TmdbTrailerProvider : ITrailerProvider
{
    private static readonly string[] Types = ["Trailer", "Teaser"];

    private readonly HttpClient _httpClient;
    private readonly AuthenticationHeaderValue _authorization;
    private readonly TmdbOptions _options;
    private readonly TimeProvider _timeProvider;
    private bool _hasAsked;

    /// <summary>
    /// Creates a provider. The token is sent only with the requests this class makes: the client is shared with the
    /// cinema connectors, so no default header is set on it.
    /// </summary>
    public TmdbTrailerProvider(HttpClient httpClient, string readAccessToken, TmdbOptions? options = null, TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(readAccessToken);
        _httpClient = httpClient;
        _authorization = new AuthenticationHeaderValue("Bearer", readAccessToken);
        _options = options ?? new TmdbOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<TrailerLookup> FindAsync(string title, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return new TrailerLookup(BackdropLookupStatus.NotFound);
        }

        try
        {
            (int? movieId, string? overview) = await FindMovieAsync(title, cancellationToken).ConfigureAwait(false);
            return movieId is not { } id
                ? new TrailerLookup(BackdropLookupStatus.NotFound)
                : await PickTrailerAsync(id, cancellationToken).ConfigureAwait(false) with { TmdbId = id, Overview = overview };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException)
        {
            // An answer that cannot be read, a network error or a time-out. The message is not kept: only the type.
            bool refused = ex is HttpRequestException
            {
                StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests,
            };
            return new TrailerLookup(refused ? BackdropLookupStatus.Refused : BackdropLookupStatus.Failed, FailureType: ex.GetType().Name);
        }
    }

    // The id of the first result that has an image or an id, as for the backdrop, with its synopsis; null when it has no id.
    private async Task<(int? Id, string? Overview)> FindMovieAsync(string title, CancellationToken cancellationToken)
    {
        using JsonDocument search = await GetJsonAsync(_options.SearchUrl(title), cancellationToken).ConfigureAwait(false);
        JsonElement results = search.RootElement.ValueKind == JsonValueKind.Object ? Property(search.RootElement, "results") : default;
        if (results.ValueKind != JsonValueKind.Array)
        {
            return search.RootElement.ValueKind is JsonValueKind.Object && results.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
                ? (null, null)
                : throw new InvalidOperationException("The search answer has no list of results.");
        }

        foreach (JsonElement result in results.EnumerateArray())
        {
            if (result.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException("A search result is not an object.");
            }

            JsonElement id = Property(result, "id");
            if (IsTruthy(Property(result, "backdrop_path")) || IsTruthy(id))
            {
                return id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out int number) && number > 0
                    ? (number, Text(result, "overview")?.Trim() is { Length: > 0 } overview ? overview : null)
                    : (null, null);
            }
        }

        return (null, null);
    }

    private async Task<TrailerLookup> PickTrailerAsync(int movieId, CancellationToken cancellationToken)
    {
        using JsonDocument document = await GetJsonAsync(_options.VideosUrl(movieId.ToString(System.Globalization.CultureInfo.InvariantCulture)), cancellationToken).ConfigureAwait(false);
        JsonElement results = document.RootElement.ValueKind == JsonValueKind.Object ? Property(document.RootElement, "results") : default;
        if (results.ValueKind != JsonValueKind.Array)
        {
            return new TrailerLookup(BackdropLookupStatus.NotFound);
        }

        var best = results.EnumerateArray()
            .Select((video, index) => (Video: video, Index: index))
            .Where(v => v.Video.ValueKind == JsonValueKind.Object
                && Text(v.Video, "site") == "YouTube"
                && TrailerKey.IsValid(Text(v.Video, "key"))
                && Types.Contains(Text(v.Video, "type"))
                && TrailerKey.Languages.Contains(Text(v.Video, "iso_639_1")))
            .Select(v => (
                Key: Text(v.Video, "key")!,
                Language: Text(v.Video, "iso_639_1")!,
                Rank: (
                    Language: IndexOf(TrailerKey.Languages, Text(v.Video, "iso_639_1")),
                    Type: Array.IndexOf(Types, Text(v.Video, "type")),
                    Official: Property(v.Video, "official").ValueKind == JsonValueKind.True ? 0 : 1,
                    v.Index)))
            .OrderBy(v => v.Rank)
            .FirstOrDefault();

        return best.Key is null
            ? new TrailerLookup(BackdropLookupStatus.NotFound)
            : new TrailerLookup(BackdropLookupStatus.Found, best.Key, best.Language);
    }

    private static int IndexOf(IReadOnlyList<string> list, string? value)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], value, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return list.Count;
    }

    private static string? Text(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken cancellationToken)
    {
        if (_hasAsked)
        {
            await Task.Delay(_options.RequestDelay, _timeProvider, cancellationToken).ConfigureAwait(false);
        }

        _hasAsked = true;
        using HttpRequestMessage request = new(HttpMethod.Get, url);
        request.Headers.Authorization = _authorization;
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return JsonDocument.Parse(body);
    }
}
