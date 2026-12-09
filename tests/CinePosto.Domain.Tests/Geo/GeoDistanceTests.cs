using CinePosto.Domain.Geo;

namespace CinePosto.Domain.Tests.Geo;

// New behaviour, not a port: the expected values come from the geometry of the sphere, not from the legacy code.
public class GeoDistanceTests
{
    [Fact]
    public void OneDegreeOfLatitude_IsAboutOneHundredElevenKilometres()
    {
        // 2 * pi * R / 360 with the mean radius of the Earth.
        Assert.Equal(111.195, GeoDistance.Kilometres(0, 0, 1, 0), precision: 3);
        Assert.Equal(111.195, GeoDistance.Kilometres(0, 0, 0, 1), precision: 3);
    }

    [Fact]
    public void TheSamePoint_IsZero_AndTheDistanceDoesNotDependOnTheDirection()
    {
        Assert.Equal(0, GeoDistance.Kilometres(43.11, 12.39, 43.11, 12.39));
        Assert.Equal(
            GeoDistance.Kilometres(43.0963682, 12.3553159, 42.57265, 12.63553),
            GeoDistance.Kilometres(42.57265, 12.63553, 43.0963682, 12.3553159),
            precision: 9);
    }

    [Fact]
    public void TwoOppositePoints_AreHalfTheCircumferenceApart()
    {
        Assert.Equal(Math.PI * GeoDistance.EarthRadiusKm, GeoDistance.Kilometres(0, 0, 0, 180), precision: 6);
    }

    [Fact]
    public void TwoCinemasOfUmbria_AreTheDistanceOfAMap()
    {
        // UCI Perugia and The Space Terni: about 62 km apart on a map, as the crow flies.
        double km = GeoDistance.Kilometres(43.0963682, 12.3553159, 42.57265, 12.63553);

        Assert.InRange(km, 61, 63);
    }

    [Theory]
    [InlineData(43.1, 12.4, true)]
    [InlineData(-90, 180, true)]
    [InlineData(90.01, 0, false)]
    [InlineData(0, -180.5, false)]
    [InlineData(double.NaN, 0, false)]
    [InlineData(0, double.PositiveInfinity, false)]
    public void IsValid_AcceptsOnlyPointsOfTheEarth(double latitude, double longitude, bool expected)
    {
        Assert.Equal(expected, GeoDistance.IsValid(latitude, longitude));
    }
}
