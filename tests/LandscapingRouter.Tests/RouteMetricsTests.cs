using LandscapingRouter.Application;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Tests;

public class RouteMetricsTests
{
    [Fact]
    public void No_stops_means_no_driving()
    {
        Assert.Equal(0, RouteMetrics.RoundTripKm(new GeoPoint(34, -84), []));
    }

    [Fact]
    public void A_single_stop_is_there_and_back()
    {
        var depot = new GeoPoint(0, 0);
        var oneWay = depot.DistanceKmTo(new GeoPoint(0, 1));

        var roundTrip = RouteMetrics.RoundTripKm(depot, [new GeoPoint(0, 1)]);

        Assert.Equal(2 * oneWay, roundTrip, precision: 6);
    }

    [Fact]
    public void Round_trip_through_two_stops_adds_every_leg()
    {
        var depot = new GeoPoint(0, 0);
        var a = new GeoPoint(0, 1);
        var b = new GeoPoint(0, 2);

        var total = RouteMetrics.RoundTripKm(depot, [a, b]);

        var expected = depot.DistanceKmTo(a) + a.DistanceKmTo(b) + b.DistanceKmTo(depot);
        Assert.Equal(expected, total, precision: 6);
    }

    [Fact]
    public void No_stops_means_no_legs()
    {
        Assert.Empty(RouteMetrics.LegsKm(new GeoPoint(34, -84), []));
    }

    [Fact]
    public void Legs_run_depot_to_first_stop_between_stops_and_back_to_the_depot()
    {
        var depot = new GeoPoint(0, 0);
        var a = new GeoPoint(0, 1);
        var b = new GeoPoint(0, 3);

        var legs = RouteMetrics.LegsKm(depot, [a, b]);

        Assert.Equal(3, legs.Count);
        Assert.Equal(depot.DistanceKmTo(a), legs[0], precision: 6);
        Assert.Equal(a.DistanceKmTo(b), legs[1], precision: 6);
        Assert.Equal(b.DistanceKmTo(depot), legs[2], precision: 6);
    }

    [Fact]
    public void The_legs_add_up_to_the_round_trip()
    {
        var depot = new GeoPoint(34.0232, -84.3616);
        GeoPoint[] stops = [new(34.05, -84.30), new(34.10, -84.40), new(33.98, -84.35)];

        var legs = RouteMetrics.LegsKm(depot, stops);

        Assert.Equal(RouteMetrics.RoundTripKm(depot, stops), legs.Sum(), precision: 6);
    }

    [Fact]
    public void A_road_route_for_the_same_stops_replaces_the_straight_line_legs()
    {
        var depot = new GeoPoint(0, 0);
        GeoPoint[] stops = [new(0, 1)];
        var road = new RoadRoute([depot, stops[0], depot], [150.0, 160.0], [100.0, 110.0]);

        var legs = RouteMetrics.LegsKm(depot, stops, road);

        Assert.Equal(new[] { 150.0, 160.0 }, legs);
    }

    [Fact]
    public void A_road_route_for_a_different_number_of_stops_is_ignored()
    {
        var depot = new GeoPoint(0, 0);
        GeoPoint[] stops = [new(0, 1), new(0, 2)];
        var roadForOneStop = new RoadRoute([depot, new GeoPoint(0, 1), depot], [150.0, 160.0], [100.0, 110.0]);

        var legs = RouteMetrics.LegsKm(depot, stops, roadForOneStop);

        Assert.Equal(RouteMetrics.LegsKm(depot, stops), legs); // falls back to straight lines
    }

    [Fact]
    public void Without_a_road_route_the_legs_are_straight_lines()
    {
        var depot = new GeoPoint(0, 0);
        GeoPoint[] stops = [new(0, 1)];

        Assert.Equal(RouteMetrics.LegsKm(depot, stops), RouteMetrics.LegsKm(depot, stops, null));
    }

    [Theory]
    [InlineData(0, false)] // no stops, nothing to fit
    [InlineData(1, true)]  // two legs: depot to the stop, and back
    [InlineData(2, false)]
    public void A_road_route_only_fits_a_day_with_one_fewer_stop_than_legs(int stopCount, bool fits)
    {
        var road = new RoadRoute([new GeoPoint(0, 0), new GeoPoint(0, 1)], [1.0, 1.0], [1.0, 1.0]);

        Assert.Equal(fits, road.FitsStops(stopCount));
    }

    [Fact]
    public void Kilometers_convert_to_miles()
    {
        Assert.Equal(1.0, RouteMetrics.KmToMiles(1.609344), precision: 6);
    }
}
