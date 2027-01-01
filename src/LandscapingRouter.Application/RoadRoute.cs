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
    IReadOnlyList<double> LegsMinutes,
    IReadOnlyList<IReadOnlyList<RoadStep>>? LegSteps = null,
    IReadOnlyList<IReadOnlyList<RoadStep>>? LegStepsSpanish = null)
{
    /// <summary>Are the Spanish written steps loaded for this route? They are only asked for when someone chooses Spanish.</summary>
    public bool HasSpanish => LegStepsSpanish is not null && LegStepsSpanish.Count == LegsKm.Count;

    /// <summary>The Spanish steps for one leg. Empty when they were not loaded, or the leg number is out of range.</summary>
    public IReadOnlyList<RoadStep> StepsSpanishFor(int leg) =>
        LegStepsSpanish is not null && leg >= 0 && leg < LegStepsSpanish.Count ? LegStepsSpanish[leg] : [];

    public double TotalKm => LegsKm.Sum();

    public double TotalMinutes => LegsMinutes.Sum();

    /// <summary>Does the service's answer include written turn-by-turn steps for at least one leg?</summary>
    public bool HasDirections => LegSteps is not null && LegSteps.Any(steps => steps.Count > 0);

    /// <summary>
    /// The written steps for one leg (0 is depot to the first stop). Empty when the service gave none for that leg,
    /// or when the leg number is out of range, so callers never have to check.
    /// </summary>
    public IReadOnlyList<RoadStep> StepsFor(int leg) =>
        LegSteps is not null && leg >= 0 && leg < LegSteps.Count ? LegSteps[leg] : [];

    /// <summary>
    /// Does this route belong to a day with <paramref name="stopCount"/> stops? A day with N stops has N + 1 legs.
    /// Checked before the road numbers are used, so a stale or mismatched route can never be shown for the wrong day.
    /// </summary>
    public bool FitsStops(int stopCount) =>
        stopCount > 0 && Path.Count >= 2 && LegsKm.Count == stopCount + 1 && LegsMinutes.Count == LegsKm.Count;
}

/// <summary>One line of written directions, such as "Turn left onto Main St", and how far it runs in kilometres.</summary>
public sealed record RoadStep(string Instruction, double Km);
