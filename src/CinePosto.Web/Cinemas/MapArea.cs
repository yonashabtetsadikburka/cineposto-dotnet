using System.Globalization;

namespace CinePosto.Web.Cinemas;

/// <summary>The part of the map that is searched, as the address carries it: <c>area=west,south,east,north</c>.</summary>
public sealed record MapArea(double West, double South, double East, double North)
{
    /// <summary>Reads the area of the address, or returns null when it is not a rectangle of the Earth.</summary>
    public static MapArea? Parse(string? text)
    {
        string[] parts = text?.Split(',') ?? [];
        if (parts.Length != 4)
        {
            return null;
        }

        double[] values = new double[4];
        for (int i = 0; i < values.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out values[i]))
            {
                return null;
            }
        }

        MapArea area = new(values[0], values[1], values[2], values[3]);
        return area is { West: >= -180, East: <= 180, South: >= -90, North: <= 90 } && area.West < area.East && area.South < area.North ? area : null;
    }

    /// <summary>The surroundings of a point: about 20 km on each side, in Italy.</summary>
    public static MapArea Around(double latitude, double longitude) =>
        new(Math.Round(longitude - 0.25, 4), Math.Round(latitude - 0.18, 4), Math.Round(longitude + 0.25, 4), Math.Round(latitude + 0.18, 4));

    /// <summary>The area as the address and the Api write it.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{West},{South},{East},{North}");
}
