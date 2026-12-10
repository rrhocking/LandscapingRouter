using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>
/// A day's route that follows real roads, as worked out by a routing service. It holds the line to draw on the map
/// and the length and driving time of each leg: depot to the first stop, stop to stop, and the last stop back
/// to the depot. Straight-line numbers (see <see cref="RouteMetrics"/>) are the fallback when there is no road route.
/// </summary>
public sealed record RoadRoute(
    IReadOnlyList<GeoPoint> Path,
    IReadOnlyList<double> LegsKm,
    IReadOnlyList<double> LegsMinutes)
{
    public double TotalKm => LegsKm.Sum();

    public double TotalMinutes => LegsMinutes.Sum();

    /// <summary>
    /// Does this route belong to a day with <paramref name="stopCount"/> stops? A day with N stops has N + 1 legs.
    /// Checked before the road numbers are used, so a stale or mismatched route can never be shown for the wrong day.
    /// </summary>
    public bool FitsStops(int stopCount) =>
        stopCount > 0 && Path.Count >= 2 && LegsKm.Count == stopCount + 1 && LegsMinutes.Count == LegsKm.Count;
}
