using LandscapingRouter.Application;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Tests;

public class DayDirectionsTests
{
    private static readonly GeoPoint Depot = new(0, 0);

    private static readonly Customer A = new() { Id = 1, Name = "Library", Address = "1 Main St", Latitude = 0, Longitude = 0.01 };
    private static readonly Customer B = new() { Id = 2, Name = "School", Address = "2 Oak Ave", Latitude = 0, Longitude = 0.02 };

    [Fact]
    public void No_stops_means_no_legs()
    {
        Assert.Empty(DayDirections.Build(Depot, [], null));
    }

    [Fact]
    public void There_is_one_leg_per_stop_plus_the_trip_back_to_the_depot()
    {
        var legs = DayDirections.Build(Depot, [A, B], null);

        Assert.Equal(3, legs.Count);
        Assert.Equal("Library", legs[0].Destination);
        Assert.Equal("1 Main St", legs[0].Address);
        Assert.Equal("School", legs[1].Destination);
        Assert.Equal(DayDirections.DepotName, legs[2].Destination);
        Assert.Null(legs[2].Address);
    }

    [Fact]
    public void Without_a_road_route_miles_are_straight_lines_and_nothing_else_is_guessed()
    {
        var legs = DayDirections.Build(Depot, [A, B], null);
        var straight = RouteMetrics.LegsKm(Depot, [A.Location, B.Location]);

        for (var i = 0; i < legs.Count; i++)
        {
            Assert.Equal(RouteMetrics.KmToMiles(straight[i]), legs[i].Miles, precision: 9);
            Assert.Null(legs[i].Minutes);
            Assert.Empty(legs[i].Steps);
        }
    }

    [Fact]
    public void With_a_road_route_miles_time_and_steps_come_from_the_road()
    {
        RoadStep[][] steps = [[new("Head east", 1.0)], [], [new("Turn left", 2.0)]];
        var road = new RoadRoute([Depot, A.Location, B.Location, Depot], [10.0, 20.0, 30.0], [1.0, 2.0, 3.0], steps);

        var legs = DayDirections.Build(Depot, [A, B], road);

        Assert.Equal(RouteMetrics.KmToMiles(10.0), legs[0].Miles, precision: 9);
        Assert.Equal(new double?[] { 1.0, 2.0, 3.0 }, legs.Select(l => l.Minutes).ToArray());
        Assert.Equal("Head east", legs[0].Steps.Single().Instruction);
        Assert.Empty(legs[1].Steps);
        Assert.Equal("Turn left", legs[2].Steps.Single().Instruction);
    }

    [Fact]
    public void A_road_route_for_a_different_number_of_stops_is_ignored()
    {
        // Two legs belong to one stop, not two.
        var road = new RoadRoute([Depot, A.Location, Depot], [10.0, 20.0], [1.0, 2.0]);

        var legs = DayDirections.Build(Depot, [A, B], road);

        Assert.All(legs, leg => Assert.Null(leg.Minutes));
        Assert.NotEqual(RouteMetrics.KmToMiles(10.0), legs[0].Miles);
    }
}
