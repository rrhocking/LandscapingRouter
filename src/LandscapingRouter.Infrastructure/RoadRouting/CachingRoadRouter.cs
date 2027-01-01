using System.Collections.Concurrent;
using LandscapingRouter.Application;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Infrastructure;

/// <summary>
/// Remembers answers so the same day is only looked up once. Good answers are kept for hours (roads do not change
/// that fast); a failure is kept for two minutes, so an outage does not trigger a new request on every click but
/// the app tries again soon after. Nothing here is saved to disk.
/// </summary>
public sealed class CachingRoadRouter(IRoadRouter inner, TimeProvider clock) : IRoadRouter
{
    private static readonly TimeSpan KeepFound = TimeSpan.FromHours(12);
    private static readonly TimeSpan KeepNotFound = TimeSpan.FromMinutes(2);
    private const int MaxEntries = 500;

    private sealed record Entry(RoadRoute? Route, DateTimeOffset Expires);

    private readonly ConcurrentDictionary<string, Entry> entries = new();

    public async Task<RoadRoute?> GetRouteAsync(IReadOnlyList<GeoPoint> waypoints, CancellationToken ct = default)
    {
        // About one metre of precision, so the same stops always give the same key.
        var key = string.Join(';', waypoints.Select(p => FormattableString.Invariant($"{p.Latitude:0.00000},{p.Longitude:0.00000}")));

        if (entries.TryGetValue(key, out var hit) && hit.Expires > clock.GetUtcNow())
            return hit.Route;

        var route = await inner.GetRouteAsync(waypoints, ct);
        Remember(key, route);
        return route;
    }

    private sealed record SpanishEntry(IReadOnlyList<IReadOnlyList<RoadStep>>? Steps, DateTimeOffset Expires);

    private readonly ConcurrentDictionary<string, SpanishEntry> spanishEntries = new();

    /// <summary>Spanish steps are remembered the same way, so choosing Spanish again for the same day costs no request.</summary>
    public async Task<IReadOnlyList<IReadOnlyList<RoadStep>>?> GetSpanishStepsAsync(IReadOnlyList<GeoPoint> waypoints, CancellationToken ct = default)
    {
        var key = string.Join(';', waypoints.Select(p => FormattableString.Invariant($"{p.Latitude:0.00000},{p.Longitude:0.00000}")));

        if (spanishEntries.TryGetValue(key, out var hit) && hit.Expires > clock.GetUtcNow())
            return hit.Steps;

        var steps = await inner.GetSpanishStepsAsync(waypoints, ct);

        var now = clock.GetUtcNow();
        if (spanishEntries.Count >= MaxEntries)
            spanishEntries.Clear(); // a hard cap, so the cache can never grow without limit
        spanishEntries[key] = new SpanishEntry(steps, now + (steps is null ? KeepNotFound : KeepFound));
        return steps;
    }

    private void Remember(string key, RoadRoute? route)
    {
        var now = clock.GetUtcNow();

        if (entries.Count >= MaxEntries)
        {
            foreach (var pair in entries.Where(e => e.Value.Expires <= now))
                entries.TryRemove(pair.Key, out _);

            if (entries.Count >= MaxEntries)
                entries.Clear(); // a hard cap, so the cache can never grow without limit
        }

        entries[key] = new Entry(route, now + (route is null ? KeepNotFound : KeepFound));
    }
}
