namespace CinePosto.Domain.Geo;

/// <summary>
/// A rectangle of the map in decimal degrees, with its edges included. Areas across the 180th meridian are not
/// supported: the cinemas are in Italy.
/// </summary>
public readonly record struct GeoBounds(double West, double South, double East, double North)
{
    /// <summary>True when both corners are points of the Earth and West/South do not exceed East/North.</summary>
    public bool IsValid => GeoDistance.IsValid(South, West) && GeoDistance.IsValid(North, East) && West <= East && South <= North;

    /// <summary>True when the point is inside the rectangle or on its edge.</summary>
    public bool Contains(double latitude, double longitude) =>
        latitude >= South && latitude <= North && longitude >= West && longitude <= East;
}
