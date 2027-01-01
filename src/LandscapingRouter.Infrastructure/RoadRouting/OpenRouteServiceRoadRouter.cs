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

    // Written directions come from an outside service, so their size is capped. A leg with more steps than this, or
    // a step with longer text, is not trusted: the leg's steps are left out and the sheet says so.
    public const int MaxStepsPerLeg = 100;
    public const int MaxInstructionLength = 200;

    private const string DirectionsPath = "v2/directions/driving-car/geojson";
    private const long MaxResponseBytes = 5 * 1024 * 1024;

    public Task<RoadRoute?> GetRouteAsync(IReadOnlyList<GeoPoint> waypoints, CancellationToken ct = default) =>
        RequestAsync(waypoints, language: null, ct);

    /// <summary>The same request with the service's language set to Spanish ("es"). Only the written steps are used.</summary>
    public async Task<IReadOnlyList<IReadOnlyList<RoadStep>>?> GetSpanishStepsAsync(IReadOnlyList<GeoPoint> waypoints, CancellationToken ct = default) =>
        (await RequestAsync(waypoints, language: "es", ct))?.LegSteps;

    // The language is one of the app's own fixed codes, never text from a visitor.
    private async Task<RoadRoute?> RequestAsync(IReadOnlyList<GeoPoint> waypoints, string? language, CancellationToken ct)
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
            var fields = new Dictionary<string, object>
            {
                ["coordinates"] = waypoints.Select(p => new[] { p.Longitude, p.Latitude }).ToList(),
                // The service only includes the per-leg totals ("segments") when instructions are on. With them off,
                // version 10.x of the service leaves "segments" out entirely.
                ["instructions"] = true
            };
            if (language is not null)
                fields["language"] = language;
            var body = JsonSerializer.Serialize(fields);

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
        var legSteps = new List<IReadOnlyList<RoadStep>>();
        foreach (var segment in feature.GetProperty("properties").GetProperty("segments").EnumerateArray())
        {
            legsKm.Add(segment.GetProperty("distance").GetDouble() / 1000.0);
            legsMinutes.Add(segment.GetProperty("duration").GetDouble() / 60.0);
            legSteps.Add(ReadSteps(segment));
        }

        // N waypoints make N - 1 legs. Anything else means the answer is not for this request.
        if (path.Count < 2 || legsKm.Count != waypointCount - 1 || legsKm.Any(d => d < 0) || legsMinutes.Any(m => m < 0))
            return null;

        return new RoadRoute(path, legsKm, legsMinutes, legSteps);
    }

    // The written steps of one leg. Anything odd (no steps, too many, no text) gives an empty list, never an error,
    // because the road line and the totals are still good without them.
    private static IReadOnlyList<RoadStep> ReadSteps(JsonElement segment)
    {
        if (!segment.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array)
            return [];

        if (steps.GetArrayLength() > MaxStepsPerLeg)
            return [];

        var list = new List<RoadStep>();
        foreach (var step in steps.EnumerateArray())
        {
            if (!step.TryGetProperty("instruction", out var text) || text.ValueKind != JsonValueKind.String)
                continue;

            var instruction = text.GetString()?.Trim();
            if (string.IsNullOrEmpty(instruction))
                continue;

            if (instruction.Length > MaxInstructionLength)
                instruction = instruction[..MaxInstructionLength];

            var km = step.TryGetProperty("distance", out var distance) && distance.ValueKind == JsonValueKind.Number
                ? Math.Max(0, distance.GetDouble() / 1000.0)
                : 0;

            list.Add(new RoadStep(instruction, km));
        }

        return list;
    }
}
