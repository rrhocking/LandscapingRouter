using System.Net;
using System.Text;
using LandscapingRouter.Application;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Tests;

// Small helpers shared by the road-routing tests. Nothing here touches the network.

/// <summary>A clock the test moves by hand.</summary>
internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => now;

    public void Advance(TimeSpan by) => now += by;
}

/// <summary>Stands in for the internet: records what was sent and answers with whatever the test chose.</summary>
internal sealed class StubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
{
    public int Calls { get; private set; }
    public HttpMethod? Method { get; private set; }
    public Uri? Uri { get; private set; }
    public string? Authorization { get; private set; }
    public string Body { get; private set; } = "";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested(); // like a real connection, give up when the caller has
        Calls++;
        Method = request.Method;
        Uri = request.RequestUri;
        Authorization = request.Headers.TryGetValues("Authorization", out var values) ? values.Single() : null;
        Body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        return respond();
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

/// <summary>A router that counts how often it is asked and answers from a queue.</summary>
internal sealed class CountingRouter(params RoadRoute?[] answers) : IRoadRouter
{
    private readonly Queue<RoadRoute?> queue = new(answers);

    public int Calls { get; private set; }

    public Task<RoadRoute?> GetRouteAsync(IReadOnlyList<GeoPoint> waypoints, CancellationToken ct = default)
    {
        Calls++;
        return Task.FromResult(queue.Count > 0 ? queue.Dequeue() : null);
    }
}

internal static class RoadSamples
{
    public static readonly GeoPoint Depot = new(34.0232, -84.3616);
    public static readonly GeoPoint StopA = new(34.0400, -84.3400);

    /// <summary>Depot, one stop, depot: three waypoints, so two legs.</summary>
    public static readonly GeoPoint[] ThreeWaypoints = [Depot, StopA, Depot];

    // The shape of a real openrouteservice answer, cut down to what the app reads.
    // Coordinates are [longitude, latitude]. Leg 1: 1,500 m in 120 s. Leg 2: 2,500 m in 300 s.
    public const string OrsAnswer = """
        {
          "type": "FeatureCollection",
          "features": [{
            "type": "Feature",
            "properties": {
              "segments": [
                { "distance": 1500.0, "duration": 120.0 },
                { "distance": 2500.0, "duration": 300.0 }
              ]
            },
            "geometry": {
              "type": "LineString",
              "coordinates": [[-84.3616, 34.0232], [-84.3500, 34.0300], [-84.3400, 34.0400], [-84.3400, 34.0400], [-84.3616, 34.0232]]
            }
          }]
        }
        """;

    // The same route with written steps, as the service sends them when instructions are on. Distances are metres.
    public const string OrsAnswerWithSteps = """
        {
          "type": "FeatureCollection",
          "features": [{
            "type": "Feature",
            "properties": {
              "segments": [
                { "distance": 1500.0, "duration": 120.0, "steps": [
                  { "distance": 900.0, "duration": 70.0, "instruction": "Head north on Main St" },
                  { "distance": 600.0, "duration": 50.0, "instruction": "Turn left onto Oak Ave" },
                  { "distance": 0.0, "duration": 0.0, "instruction": "Arrive at your destination" }
                ] },
                { "distance": 2500.0, "duration": 300.0 }
              ]
            },
            "geometry": {
              "type": "LineString",
              "coordinates": [[-84.3616, 34.0232], [-84.3500, 34.0300], [-84.3400, 34.0400], [-84.3400, 34.0400], [-84.3616, 34.0232]]
            }
          }]
        }
        """;

    public static RoadRoute SomeRoute() =>
        new([Depot, StopA, Depot], [1.5, 2.5], [2.0, 5.0]);
}
