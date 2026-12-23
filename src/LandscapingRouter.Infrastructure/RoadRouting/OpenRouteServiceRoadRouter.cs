using System.Text;
using System.Text.Json;
using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.Extensions.Logging;

namespace LandscapingRouter.Infrastructure;

/// <summary>
/// Asks the openrouteservice.org Directions API for the driving route through the waypoints, using OpenStreetMap
/// road data. One request covers a whole day. It never throws for service problems: any failure is logged
/// (status code only, never the key or the response) and answered with null so the caller falls back to straight lines.
/// </summary>
public sealed class OpenRouteServiceRoadRouter(
    HttpClient http,
    string apiKey,
    RequestBudget budget,
    ILogger<OpenRouteServiceRoadRouter> logger) : IRoadRouter
{
    /// <summary>The service refuses routes with more waypoints than this.</summary>
    public const int MaxWaypoints = 50;

    private const string DirectionsPath = "v2/directions/driving-car/geojson";
    private const long MaxResponseBytes = 5 * 1024 * 1024;

    public async Task<RoadRoute?> GetRouteAsync(IReadOnlyList<GeoPoint> waypoints, CancellationToken ct = default)
    {
        if (waypoints.Count < 2 || waypoints.Count > MaxWaypoints)
            return null;

        if (!budget.TryTake())
        {
            logger.LogWarning("Road routing skipped: the app's own request limit was reached.");
            return null;
        }

        try
        {
            // The service wants longitude first, then latitude.
            var body = JsonSerializer.Serialize(new
            {
                coordinates = waypoints.Select(p => new[] { p.Longitude, p.Latitude }),
                // Turn-by-turn text is not used, but the service only includes the per-leg totals ("segments") when
                // instructions are on. With them off, version 10.x of the service leaves "segments" out entirely.
                instructions = true
            });

            using var request = new HttpRequestMessage(HttpMethod.Post, DirectionsPath)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            // The key travels in a header, never in the address, so it does not end up in logs.
            request.Headers.TryAddWithoutValidation("Authorization", apiKey);
            request.Headers.Accept.ParseAdd("application/geo+json");

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Road routing service answered HTTP {Status}.", (int)response.StatusCode);
                return null;
            }

            if (response.Content.Headers.ContentLength is > MaxResponseBytes)
            {
                logger.LogWarning("Road routing answer was larger than expected and was ignored.");
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            return Parse(stream, waypoints.Count);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // the caller gave up (for example the visitor changed day); that is not a service failure
        }
        catch (Exception ex)
        {
            // Timeouts, network errors and unreadable answers all end here. Only the kind of error is logged.
            logger.LogWarning("Road routing failed ({Kind}).", ex.GetType().Name);
            return null;
        }
    }

    // Reads the GeoJSON answer: the road line, and the distance (metres) and time (seconds) of each leg.
    private static RoadRoute? Parse(Stream stream, int waypointCount)
    {
        using var document = JsonDocument.Parse(stream);
        var feature = document.RootElement.GetProperty("features")[0];

        var path = new List<GeoPoint>();
        foreach (var position in feature.GetProperty("geometry").GetProperty("coordinates").EnumerateArray())
        {
            // About one metre of precision is plenty for a map line, and keeps what is sent to the browser small.
            var point = new GeoPoint(Math.Round(position[1].GetDouble(), 5), Math.Round(position[0].GetDouble(), 5));
            if (path.Count == 0 || path[^1] != point)
                path.Add(point);
        }

        var legsKm = new List<double>();
        var legsMinutes = new List<double>();
        foreach (var segment in feature.GetProperty("properties").GetProperty("segments").EnumerateArray())
        {
            legsKm.Add(segment.GetProperty("distance").GetDouble() / 1000.0);
            legsMinutes.Add(segment.GetProperty("duration").GetDouble() / 60.0);
        }

        // N waypoints make N - 1 legs. Anything else means the answer is not for this request.
        if (path.Count < 2 || legsKm.Count != waypointCount - 1 || legsKm.Any(d => d < 0) || legsMinutes.Any(m => m < 0))
            return null;

        return new RoadRoute(path, legsKm, legsMinutes);
    }
}
