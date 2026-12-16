using System.Globalization;

namespace CinePosto.Web.Texts;

/// <summary>
/// How every page writes a distance, so that no card ever says "a 0,0 km": under 100 m "nella tua città", under 1 km
/// in metres by hundreds ("a 900 m"), up to 10 km with one decimal ("a 4,0 km"), then in whole kilometres ("a 36 km").
/// </summary>
public static class DistanceText
{
    /// <summary>The distance as a page writes it.</summary>
    public static string Of(double km, Translator texts, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(culture);

        if (double.IsNaN(km) || km < 0.1)
        {
            return texts["distance.inYourCity"];
        }

        if (km < 1)
        {
            int metres = (int)Math.Round(km * 10, MidpointRounding.AwayFromZero) * 100;
            if (metres < 1000)
            {
                return texts.Format("distance.metres", ("m", metres.ToString(culture)));
            }
        }

        double tenths = Math.Round(km, 1, MidpointRounding.AwayFromZero);
        return tenths < 10
            ? texts.Format("home.distance", ("km", Math.Max(tenths, 1).ToString("0.0", culture)))
            : texts.Format("home.distance", ("km", Math.Round(km, MidpointRounding.AwayFromZero).ToString("0", culture)));
    }
}
