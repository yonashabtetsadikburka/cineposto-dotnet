namespace CinePosto.Domain.Geo;

/// <summary>Distances between two points of the Earth, for "how far is this cinema" and for sorting by distance.</summary>
public static class GeoDistance
{
    /// <summary>Mean radius of the Earth in kilometres.</summary>
    public const double EarthRadiusKm = 6371.0088;

    /// <summary>
    /// The distance in kilometres along the surface (haversine formula, on a sphere). For the distances of a city its
    /// error is far below the precision of the stored coordinates.
    /// </summary>
    public static double Kilometres(double fromLatitude, double fromLongitude, double toLatitude, double toLongitude)
    {
        double dLat = Radians(toLatitude - fromLatitude);
        double dLon = Radians(toLongitude - fromLongitude);
        double a = (Math.Sin(dLat / 2) * Math.Sin(dLat / 2))
            + (Math.Cos(Radians(fromLatitude)) * Math.Cos(Radians(toLatitude)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2));
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>True for a latitude between -90 and 90 and a longitude between -180 and 180, both finite.</summary>
    public static bool IsValid(double latitude, double longitude) =>
        double.IsFinite(latitude) && double.IsFinite(longitude)
        && latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;

    private static double Radians(double degrees) => degrees * Math.PI / 180;
}
