using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>Small, pure calculations about a route. Easy to unit test.</summary>
public static class RouteMetrics
{
    private const double KmPerMile = 1.609344;

    /// <summary>Straight-line distance from the depot through each stop in order and back to the depot.</summary>
    public static double RoundTripKm(GeoPoint depot, IEnumerable<GeoPoint> stopsInOrder)
    {
        var total = 0.0;
        var current = depot;
        var anyStops = false;

        foreach (var stop in stopsInOrder)
        {
            total += current.DistanceKmTo(stop);
            current = stop;
            anyStops = true;
        }

        if (anyStops)
            total += current.DistanceKmTo(depot);

        return total;
    }

    public static double KmToMiles(double km) => km / KmPerMile;
}
