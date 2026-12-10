using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>Small, pure calculations about a route. Easy to unit test.</summary>
public static class RouteMetrics
{
    private const double KmPerMile = 1.609344;

    /// <summary>
    /// Straight-line length of each leg of the day: depot to the first stop, stop to stop, and the last stop back
    /// to the depot. Empty when there are no stops; otherwise one entry more than there are stops.
    /// </summary>
    public static IReadOnlyList<double> LegsKm(GeoPoint depot, IEnumerable<GeoPoint> stopsInOrder)
    {
        var legs = new List<double>();
        var current = depot;

        foreach (var stop in stopsInOrder)
        {
            legs.Add(current.DistanceKmTo(stop));
            current = stop;
        }

        if (legs.Count > 0)
            legs.Add(current.DistanceKmTo(depot));

        return legs;
    }

    /// <summary>
    /// The length of each leg of the day, by road when a road route for exactly these stops is available and as a
    /// straight line otherwise. The same shape as the straight-line overload: one more leg than there are stops.
    /// </summary>
    public static IReadOnlyList<double> LegsKm(GeoPoint depot, IReadOnlyList<GeoPoint> stopsInOrder, RoadRoute? road) =>
        road is not null && road.FitsStops(stopsInOrder.Count)
            ? road.LegsKm
            : LegsKm(depot, stopsInOrder);

    /// <summary>Straight-line distance from the depot through each stop in order and back to the depot.</summary>
    public static double RoundTripKm(GeoPoint depot, IEnumerable<GeoPoint> stopsInOrder) =>
        LegsKm(depot, stopsInOrder).Sum();

    public static double KmToMiles(double km) => km / KmPerMile;
}
