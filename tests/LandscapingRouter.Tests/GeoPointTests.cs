using LandscapingRouter.Domain;

namespace LandscapingRouter.Tests;

public class GeoPointTests
{
    [Fact]
    public void One_degree_of_longitude_at_the_equator_is_about_111_km()
    {
        var km = new GeoPoint(0, 0).DistanceKmTo(new GeoPoint(0, 1));
        Assert.InRange(km, 110.5, 111.8);
    }

    [Fact]
    public void Distance_is_zero_to_the_same_point_and_symmetric()
    {
        var a = new GeoPoint(34.02, -84.36);
        var b = new GeoPoint(34.10, -84.20);
        Assert.Equal(0, a.DistanceKmTo(a), precision: 6);
        Assert.Equal(a.DistanceKmTo(b), b.DistanceKmTo(a), precision: 9);
    }
}
