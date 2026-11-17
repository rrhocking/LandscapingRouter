using LandscapingRouter.Application;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Tests;

public class NearestNeighborRouteSolverTests
{
    private static Customer At(int id, double lon) =>
        new() { Id = id, Name = $"C{id}", Latitude = 0, Longitude = lon };

    [Fact]
    public void Visits_stops_nearest_first_along_a_line()
    {
        var stops = new List<Customer> { At(3, 3), At(1, 1), At(2, 2) };

        var ordered = new NearestNeighborRouteSolver().Sequence(stops, new GeoPoint(0, 0));

        Assert.Equal(new[] { 1, 2, 3 }, ordered.Select(c => c.Id));
    }

    [Fact]
    public void Empty_input_gives_empty_route()
    {
        var ordered = new NearestNeighborRouteSolver().Sequence([], new GeoPoint(0, 0));
        Assert.Empty(ordered);
    }

    [Fact]
    public void Does_not_change_the_callers_list()
    {
        var stops = new List<Customer> { At(2, 2), At(1, 1) };

        new NearestNeighborRouteSolver().Sequence(stops, new GeoPoint(0, 0));

        Assert.Equal(new[] { 2, 1 }, stops.Select(c => c.Id));
    }
}
