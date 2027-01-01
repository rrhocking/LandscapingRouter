using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>One drive of the day: where it ends, how far it is, how long it takes (if known) and the written steps (if any).</summary>
public sealed record DirectionsLeg(
    string Destination,
    string? Address,
    double Miles,
    double? Minutes,
    IReadOnlyList<RoadStep> Steps,
    IReadOnlyList<RoadStep>? StepsSpanish = null);

/// <summary>
/// Puts together the drives of one day for the screen and the printed sheet, so both show the same thing.
/// Pure logic with no page code, which makes it easy to unit test.
/// </summary>
public static class DayDirections
{
    /// <summary>What the last drive of the day is called.</summary>
    public const string DepotName = "the depot";

    /// <summary>
    /// One leg per stop, plus the last stop's drive back to the depot. Leg k ends at stop k (counting from 0), and the
    /// leg one past the last stop ends at the depot. Empty when there are no stops. Miles, drive time and steps come
    /// from the road route when it belongs to exactly these stops. Otherwise miles are straight lines and there is
    /// no drive time and no steps, because none are guessed.
    /// </summary>
    public static IReadOnlyList<DirectionsLeg> Build(GeoPoint depot, IReadOnlyList<Customer> stopsInOrder, RoadRoute? road)
    {
        if (stopsInOrder.Count == 0)
            return [];

        var locations = stopsInOrder.Select(c => c.Location).ToList();
        var km = RouteMetrics.LegsKm(depot, locations, road);
        var byRoad = road is not null && road.FitsStops(locations.Count);

        var legs = new List<DirectionsLeg>(stopsInOrder.Count + 1);
        for (var leg = 0; leg <= stopsInOrder.Count; leg++)
        {
            var customer = leg < stopsInOrder.Count ? stopsInOrder[leg] : null;

            double? minutes = null;
            IReadOnlyList<RoadStep> steps = [];
            IReadOnlyList<RoadStep> stepsSpanish = [];
            if (byRoad)
            {
                minutes = road!.LegsMinutes[leg];
                steps = road.StepsFor(leg);
                stepsSpanish = road.StepsSpanishFor(leg);
            }

            legs.Add(new DirectionsLeg(
                customer?.Name ?? DepotName,
                customer?.Address,
                RouteMetrics.KmToMiles(km[leg]),
                minutes,
                steps,
                stepsSpanish));
        }

        return legs;
    }
}
