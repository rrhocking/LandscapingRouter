using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>
/// A simple greedy heuristic: always drive to the closest remaining stop.
/// Not optimal, but fast and easy to explain. Later we can add an OR-Tools
/// implementation of IRouteSolver without touching any caller.
/// </summary>
/// 

public sealed class NearestNeighborRouteSolver : IRouteSolver
{

    //***This engine where the routes are created. 
    public IReadOnlyList<Customer> Sequence(IReadOnlyList<Customer> stops, GeoPoint start)
    {
        var remaining = stops.ToList(); // copy, so we never mutate the caller's list
        var ordered = new List<Customer>(remaining.Count);
        var current = start;

        while (remaining.Count > 0)
        {
            var origin = current;
            var next = remaining.MinBy(c => origin.DistanceKmTo(c.Location))!;
            ordered.Add(next);
            remaining.Remove(next);
            current = next.Location;
        }

        return ordered;
    }
}
