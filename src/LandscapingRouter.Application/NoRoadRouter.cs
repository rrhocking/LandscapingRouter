using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>
/// The router used when road routing is switched off: it never has an answer, so the app keeps using straight lines.
/// This is the safe default, including for Private mode.
/// </summary>
public sealed class NoRoadRouter : IRoadRouter
{
    public Task<RoadRoute?> GetRouteAsync(IReadOnlyList<GeoPoint> waypoints, CancellationToken ct = default) =>
        Task.FromResult<RoadRoute?>(null);
}
