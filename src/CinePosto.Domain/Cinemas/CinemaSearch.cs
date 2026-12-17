using System.Globalization;
using System.Text;
using CinePosto.Domain.Geo;
using CinePosto.Domain.Models;
using CinePosto.Domain.Text;

namespace CinePosto.Domain.Cinemas;

/// <summary>The orders of a search of cinemas.</summary>
public enum CinemaSort
{
    /// <summary>The nearest first when there is a point to measure from, else by name.</summary>
    Default,

    /// <summary>By name.</summary>
    Name,

    /// <summary>The cinemas with more films on the day first, then as <see cref="Default"/>.</summary>
    Films,
}

/// <summary>What to look for. Every condition that is set has to hold; none set finds every cinema.</summary>
public sealed record CinemaSearchQuery
{
    /// <summary>The value of <see cref="Chains"/> for the cinemas of no chain.</summary>
    public const string Independent = "independent";

    /// <summary>Words of the name, the city or the province, without regard to case and accents.</summary>
    public string? Text { get; init; }

    /// <summary>Where distances are measured from.</summary>
    public (double Latitude, double Longitude)? From { get; init; }

    /// <summary>The largest distance from <see cref="From"/>; ignored without it.</summary>
    public double? RadiusKm { get; init; }

    /// <summary>The rectangle of the map the cinemas have to be in.</summary>
    public GeoBounds? Bounds { get; init; }

    /// <summary>The slug of the region, such as <c>umbria</c>.</summary>
    public string? Region { get; init; }

    /// <summary>The slug of the province.</summary>
    public string? Province { get; init; }

    /// <summary>The slug of the city.</summary>
    public string? City { get; init; }

    /// <summary>The chains to keep (<see cref="CinemaChains"/> or <see cref="Independent"/>); none keeps every cinema.</summary>
    public IReadOnlyList<string> Chains { get; init; } = [];

    /// <summary>Only the cinemas that show something on the day.</summary>
    public bool WithShowingsOnly { get; init; }

    /// <summary>The order.</summary>
    public CinemaSort Sort { get; init; }

    /// <summary>Which page, from 1.</summary>
    public int Page { get; init; } = 1;

    /// <summary>How many cinemas a page has.</summary>
    public int PageSize { get; init; } = 24;
}

/// <summary>A cinema that was found: its distance when there is a point, its films of the day, its next start time.</summary>
public sealed record CinemaMatch(Cinema Cinema, double? DistanceKm, int FilmCount, TimeOnly? NextTime);

/// <summary>How many cinemas a chain has; <see cref="CinemaSearchQuery.Independent"/> stands for those of no chain.</summary>
public sealed record ChainCount(string Chain, int Count);

/// <summary>One page of the cinemas found.</summary>
/// <param name="Total">How many cinemas were found, on all the pages.</param>
/// <param name="OutsideRadius">How many more would be found without the radius.</param>
/// <param name="Items">The cinemas of the page.</param>
/// <param name="Chains">
/// How many cinemas each chain has in the place, the radius and the text asked for. The filters (the chains and
/// "with showings only") do not change these counts, so each choice can show its own.
/// </param>
public sealed record CinemaSearchResult(int Total, int OutsideRadius, IReadOnlyList<CinemaMatch> Items, IReadOnlyList<ChainCount> Chains);

/// <summary>
/// The rules of the search of cinemas, for the list and for the map: which ones match, in which order, and which page.
/// It works on cinemas already read: a few hundred rows, even for all of Italy.
/// </summary>
public static class CinemaSearch
{
    private static readonly string[] CountedChains = [CinemaChains.Uci, CinemaChains.TheSpace, CinemaSearchQuery.Independent];

    /// <summary>
    /// Runs the search. <paramref name="programmes"/> are those of the day asked for (empty when none was);
    /// <paramref name="after"/> is the time from which a start time counts as the next one.
    /// </summary>
    public static CinemaSearchResult Run(
        IReadOnlyList<Cinema> cinemas,
        IReadOnlyList<CinemaDayProgramme> programmes,
        CinemaSearchQuery query,
        TimeOnly? after = null)
    {
        ArgumentNullException.ThrowIfNull(cinemas);
        ArgumentNullException.ThrowIfNull(programmes);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfLessThan(query.Page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(query.PageSize, 1);

        Dictionary<string, CinemaDayProgramme> bySlug = programmes.ToDictionary(p => p.CinemaSlug, StringComparer.Ordinal);
        string[] words = Fold(query.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        List<CinemaMatch> candidates = [.. cinemas
            .Where(c => IsInPlace(c, query) && HasWords(c, words))
            .Select(c =>
            {
                CinemaDayProgramme? day = bySlug.GetValueOrDefault(c.Slug);
                double? distance = query.From is (double latitude, double longitude)
                    ? GeoDistance.Kilometres(latitude, longitude, c.Latitude, c.Longitude)
                    : null;
                TimeOnly? next = day?.Times.Where(t => after is null || t >= after).Order().Cast<TimeOnly?>().FirstOrDefault();
                return new CinemaMatch(c, distance, day?.FilmCount ?? 0, next);
            })];
        bool IsInRadius(CinemaMatch match) => query.RadiusKm is null || match.DistanceKm is null || match.DistanceKm <= query.RadiusKm;

        List<CinemaMatch> matches = [.. candidates
            .Where(m => (query.Chains.Count == 0 || query.Chains.Any(chain => IsOfChain(m.Cinema, chain)))
                && (!query.WithShowingsOnly || m.FilmCount > 0))];
        List<CinemaMatch> inside = [.. matches.Where(IsInRadius)];

        IOrderedEnumerable<CinemaMatch> ordered = query.Sort switch
        {
            CinemaSort.Name => inside.OrderBy(m => m.Cinema.Name, StringComparer.InvariantCultureIgnoreCase),
            CinemaSort.Films => inside.OrderByDescending(m => m.FilmCount).ThenBy(m => m.DistanceKm ?? 0),
            _ => inside.OrderBy(m => m.DistanceKm ?? 0),
        };
        IEnumerable<CinemaMatch> page = ordered
            .ThenBy(m => m.Cinema.Name, StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(m => m.Cinema.Slug, StringComparer.Ordinal)
            .Skip((int)Math.Min((query.Page - 1L) * query.PageSize, int.MaxValue))
            .Take(query.PageSize);

        return new CinemaSearchResult(
            inside.Count,
            matches.Count - inside.Count,
            [.. page],
            [.. CountedChains.Select(chain => new ChainCount(chain, candidates.Count(m => IsInRadius(m) && IsOfChain(m.Cinema, chain))))]);
    }

    private static bool IsInPlace(Cinema cinema, CinemaSearchQuery query) =>
        IsPlace(query.Region, cinema.Region)
        && IsPlace(query.Province, cinema.Province)
        && IsPlace(query.City, cinema.City)
        && (query.Bounds is not GeoBounds bounds || bounds.Contains(cinema.Latitude, cinema.Longitude));

    private static bool IsPlace(string? slug, string? name) =>
        string.IsNullOrEmpty(slug) || (!string.IsNullOrEmpty(name) && string.Equals(Slug.From(name), slug, StringComparison.Ordinal));

    private static bool IsOfChain(Cinema cinema, string chain) =>
        string.Equals(cinema.Chain, chain == CinemaSearchQuery.Independent ? null : chain, StringComparison.Ordinal);

    // Every word has to start a word of the cinema: "spa ter" finds "The Space Cinema Terni".
    private static bool HasWords(Cinema cinema, string[] words)
    {
        if (words.Length == 0)
        {
            return true;
        }

        string[] own = Fold($"{cinema.Name} {cinema.City} {cinema.Province}").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.All(w => own.Any(o => o.StartsWith(w, StringComparison.Ordinal)));
    }

    /// <summary>Lowercase, without accents, with anything that is not a letter or a digit turned into a space.</summary>
    private static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        StringBuilder builder = new(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
            }
        }

        return builder.ToString();
    }
}
