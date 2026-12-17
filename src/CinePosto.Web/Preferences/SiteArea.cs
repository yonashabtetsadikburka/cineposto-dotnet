using System.Globalization;
using CinePosto.Web.Catalog;

namespace CinePosto.Web.Preferences;

/// <summary>
/// The one area of the site: a city and how far around it, or the whole of its region. Home, films, film and cinemas all
/// read this one, so a number means the same on every page. It comes from two cookies, never from the address.
/// </summary>
/// <param name="City">The city distances are measured from. Empty only when the cinemas could not be read.</param>
/// <param name="RadiusKm">One of <see cref="Radii"/>, or <see cref="WholeRegion"/>.</param>
/// <param name="Center">The middle of the cinemas of the city, or null without a city.</param>
/// <param name="RegionSlug">The region of the city, or null when its cinemas do not say it.</param>
public sealed record SiteArea(string City, int RadiusKm, GeoPoint? Center, string? RegionSlug)
{
    /// <summary>The value of the radius that means the whole region.</summary>
    public const int WholeRegion = 0;

    /// <summary>The radius of a visitor who has not chosen one.</summary>
    public const int DefaultRadius = 30;

    /// <summary>How <see cref="WholeRegion"/> is written in the form and in the cookie.</summary>
    public const string WholeRegionText = "tutta";

    /// <summary>The distances offered, in kilometres.</summary>
    public static readonly IReadOnlyList<int> Radii = [15, 30, 50];

    /// <summary>True when the area has no limit of distance.</summary>
    public bool IsWholeRegion => RadiusKm == WholeRegion || Center is null;

    /// <summary>The distance that limits the area, or null for the whole region.</summary>
    public int? LimitKm => IsWholeRegion ? null : RadiusKm;

    /// <summary>The area around a city with cinemas.</summary>
    public static SiteArea Around(IReadOnlyList<CinemaInfo> cinemas, string city, int radiusKm)
    {
        ArgumentNullException.ThrowIfNull(cinemas);
        return new SiteArea(
            city,
            radiusKm,
            Zone.CenterOf(cinemas, city),
            cinemas.FirstOrDefault(c => city.Length > 0 && string.Equals(c.City, city, StringComparison.Ordinal))?.RegionSlug);
    }

    /// <summary>True when the cinema is in the area. The distance is the exact one, not the rounded one of the Api.</summary>
    public bool Contains(CinemaInfo cinema)
    {
        ArgumentNullException.ThrowIfNull(cinema);
        return LimitKm is int km
            ? Zone.Kilometres(Center!.Value, new GeoPoint(cinema.Latitude, cinema.Longitude)) <= km
            : RegionSlug is null || string.Equals(cinema.RegionSlug, RegionSlug, StringComparison.Ordinal);
    }

    /// <summary>The cinemas of the area, in the order they came.</summary>
    public IReadOnlyList<CinemaInfo> Within(IReadOnlyList<CinemaInfo> cinemas) => [.. cinemas.Where(Contains)];

    /// <summary>The radius after the given one, or <see cref="WholeRegion"/> after the widest.</summary>
    public static int Wider(int radiusKm) => Radii.FirstOrDefault(r => r > radiusKm, WholeRegion);

    /// <summary>The radius written in a form or a cookie, or null when it is not one of those offered.</summary>
    public static int? ParseRadius(string? text) =>
        text == WholeRegionText ? WholeRegion
        : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int km) && Radii.Contains(km) ? km
        : null;

    /// <summary>The radius as <see cref="ParseRadius"/> reads it.</summary>
    public static string RadiusText(int radiusKm) =>
        radiusKm == WholeRegion ? WholeRegionText : radiusKm.ToString(CultureInfo.InvariantCulture);
}
