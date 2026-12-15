using CinePosto.Web.Catalog;

namespace CinePosto.Web.Preferences;

/// <summary>
/// The zone of the site is always a city that has a cinema: the one the visitor chose, else a default. Never the whole
/// of Italy. Distances are measured from the middle of the cinemas of that city.
/// </summary>
public static class Zone
{
    private const double EarthRadiusKm = 6371.0088;

    /// <summary>
    /// The largest city by population of each region the site covers, by the slug of the region. The catalog has no
    /// population, so it is written here; a region that is not listed falls back to its city with most cinemas.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> LargestCity = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["umbria"] = "Perugia",
    };

    /// <summary>
    /// The city shown when the visitor has not chosen one: the largest city of the region with most cinemas, when it has
    /// a cinema; else the city of that region with most cinemas, a tie going to the first name in alphabetical order.
    /// Empty when there is no cinema.
    /// </summary>
    public static string DefaultCity(IReadOnlyList<CinemaInfo> cinemas)
    {
        ArgumentNullException.ThrowIfNull(cinemas);
        List<CinemaInfo> placed = [.. cinemas.Where(c => !string.IsNullOrEmpty(c.City))];
        if (placed.Count == 0)
        {
            return string.Empty;
        }

        string region = placed.GroupBy(c => c.RegionSlug ?? string.Empty, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .First().Key;
        if (LargestCity.TryGetValue(region, out string? largest) && placed.Any(c => string.Equals(c.City, largest, StringComparison.Ordinal)))
        {
            return largest;
        }

        return placed.Where(c => (c.RegionSlug ?? string.Empty) == region)
            .GroupBy(c => c.City, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .First().Key;
    }

    /// <summary>The middle of the cinemas of a city, or <see langword="null"/> when it has none.</summary>
    public static GeoPoint? CenterOf(IReadOnlyList<CinemaInfo> cinemas, string city)
    {
        ArgumentNullException.ThrowIfNull(cinemas);
        List<CinemaInfo> inCity = [.. cinemas.Where(c => city.Length > 0 && string.Equals(c.City, city, StringComparison.Ordinal))];
        return inCity.Count == 0 ? null : new GeoPoint(inCity.Average(c => c.Latitude), inCity.Average(c => c.Longitude));
    }

    /// <summary>
    /// The city with cinemas whose middle is nearest to a point: what "near me" remembers instead of the position.
    /// <see langword="null"/> when there is no cinema.
    /// </summary>
    public static string? NearestCity(IReadOnlyList<CinemaInfo> cinemas, GeoPoint point)
    {
        ArgumentNullException.ThrowIfNull(cinemas);
        return cinemas.Select(c => c.City).Where(c => !string.IsNullOrEmpty(c)).Distinct(StringComparer.Ordinal)
            .Select(city => (City: city, Km: Kilometres(point, CenterOf(cinemas, city)!.Value)))
            .OrderBy(x => x.Km)
            .ThenBy(x => x.City, StringComparer.Ordinal)
            .Select(x => x.City)
            .FirstOrDefault();
    }

    /// <summary>The great-circle distance between two points, in kilometres.</summary>
    public static double Kilometres(GeoPoint a, GeoPoint b)
    {
        static double Radians(double degrees) => degrees * Math.PI / 180;
        double dLat = Radians(b.Latitude - a.Latitude);
        double dLon = Radians(b.Longitude - a.Longitude);
        double h = Math.Pow(Math.Sin(dLat / 2), 2) + (Math.Cos(Radians(a.Latitude)) * Math.Cos(Radians(b.Latitude)) * Math.Pow(Math.Sin(dLon / 2), 2));
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}
