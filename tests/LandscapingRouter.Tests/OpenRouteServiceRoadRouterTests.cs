using System.Net;
using System.Text.Json;
using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace LandscapingRouter.Tests;

public class OpenRouteServiceRoadRouterTests
{
    private const string Key = "test-key-123";

    private static OpenRouteServiceRoadRouter Build(StubHandler handler, int perMinute = 100, int perDay = 100) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://ors.example.test/") },
            Key,
            new RequestBudget(perMinute, perDay, new ManualClock()),
            NullLogger<OpenRouteServiceRoadRouter>.Instance);

    [Fact]
    public async Task Reads_the_road_line_and_the_leg_totals()
    {
        var handler = new StubHandler(() => StubHandler.Json(RoadSamples.OrsAnswer));

        var route = await Build(handler).GetRouteAsync(RoadSamples.ThreeWaypoints);

        Assert.NotNull(route);
        Assert.Equal(new[] { 1.5, 2.5 }, route.LegsKm);        // metres become kilometres
        Assert.Equal(new[] { 2.0, 5.0 }, route.LegsMinutes);   // seconds become minutes
        Assert.Equal(4.0, route.TotalKm, precision: 6);
        Assert.Equal(7.0, route.TotalMinutes, precision: 6);
        Assert.True(route.FitsStops(1));
    }

    [Fact]
    public async Task Reads_the_written_steps_of_each_leg()
    {
        var handler = new StubHandler(() => StubHandler.Json(RoadSamples.OrsAnswerWithSteps));

        var route = await Build(handler).GetRouteAsync(RoadSamples.ThreeWaypoints);

        Assert.NotNull(route);
        Assert.True(route.HasDirections);

        var first = route.StepsFor(0);
        Assert.Equal(3, first.Count);
        Assert.Equal("Head north on Main St", first[0].Instruction);
        Assert.Equal(0.9, first[0].Km, precision: 6);   // metres become kilometres
        Assert.Equal(0.0, first[2].Km, precision: 6);

        // The second leg came with no steps. That is not an error, the leg just has no written directions.
        Assert.Empty(route.StepsFor(1));
        Assert.Empty(route.StepsFor(5));
        Assert.Empty(route.StepsFor(-1));
    }

    [Fact]
    public async Task An_answer_without_steps_still_gives_a_route()
    {
        var handler = new StubHandler(() => StubHandler.Json(RoadSamples.OrsAnswer));

        var route = await Build(handler).GetRouteAsync(RoadSamples.ThreeWaypoints);

        Assert.NotNull(route);
        Assert.False(route.HasDirections);
        Assert.Empty(route.StepsFor(0));
    }

    [Fact]
    public async Task Very_long_step_text_is_cut_short()
    {
        var longText = new string('x', OpenRouteServiceRoadRouter.MaxInstructionLength + 50);
        var answer = RoadSamples.OrsAnswerWithSteps.Replace("Head north on Main St", longText);
        var handler = new StubHandler(() => StubHandler.Json(answer));

        var route = await Build(handler).GetRouteAsync(RoadSamples.ThreeWaypoints);

        Assert.NotNull(route);
        Assert.Equal(OpenRouteServiceRoadRouter.MaxInstructionLength, route.StepsFor(0)[0].Instruction.Length);
    }

    [Fact]
    public async Task A_leg_with_too_many_steps_gets_no_written_directions_but_keeps_its_totals()
    {
        var steps = string.Join(",", Enumerable.Repeat(
            """{ "distance": 10.0, "duration": 1.0, "instruction": "Continue" }""",
            OpenRouteServiceRoadRouter.MaxStepsPerLeg + 1));
        var answer = RoadSamples.OrsAnswer.Replace(
            """{ "distance": 1500.0, "duration": 120.0 }""",
            "{ \"distance\": 1500.0, \"duration\": 120.0, \"steps\": [" + steps + "] }");
        var handler = new StubHandler(() => StubHandler.Json(answer));

        var route = await Build(handler).GetRouteAsync(RoadSamples.ThreeWaypoints);

        Assert.NotNull(route);
        Assert.Empty(route.StepsFor(0));
        Assert.Equal(1.5, route.LegsKm[0], precision: 6);
    }

    [Fact]
    public async Task The_road_line_is_latitude_first_and_drops_repeated_points()
    {
        var handler = new StubHandler(() => StubHandler.Json(RoadSamples.OrsAnswer));

        var route = await Build(handler).GetRouteAsync(RoadSamples.ThreeWaypoints);

        Assert.NotNull(route);
        // The service answers [longitude, latitude]. The app uses latitude first, and the doubled point is removed.
        Assert.Equal(4, route.Path.Count);
        Assert.Equal(new GeoPoint(34.0232, -84.3616), route.Path[0]);
        Assert.Equal(new GeoPoint(34.0400, -84.3400), route.Path[2]);
    }

    [Fact]
    public async Task Sends_one_post_with_longitude_first_and_the_key_in_a_header_not_the_address()
    {
        var handler = new StubHandler(() => StubHandler.Json(RoadSamples.OrsAnswer));

        await Build(handler).GetRouteAsync(RoadSamples.ThreeWaypoints);

        Assert.Equal(1, handler.Calls);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("/v2/directions/driving-car/geojson", handler.Uri!.AbsolutePath);
        Assert.Equal(Key, handler.Authorization);
        Assert.DoesNotContain(Key, handler.Uri.ToString());

        using var body = JsonDocument.Parse(handler.Body);
        var coordinates = body.RootElement.GetProperty("coordinates");
        Assert.Equal(3, coordinates.GetArrayLength());
        Assert.Equal(-84.3616, coordinates[0][0].GetDouble(), precision: 6); // longitude first
        Assert.Equal(34.0232, coordinates[0][1].GetDouble(), precision: 6);
        // Without instructions the service omits the per-leg totals the app needs.
        Assert.True(body.RootElement.GetProperty("instructions").GetBoolean());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task A_service_error_means_no_road_route(HttpStatusCode status)
    {
        var handler = new StubHandler(() => StubHandler.Json("{}", status));

        Assert.Null(await Build(handler).GetRouteAsync(RoadSamples.ThreeWaypoints));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("""{ "features": [] }""")]
    [InlineData("""{ "features": [{ "properties": { "summary": { "distance": 1.0, "duration": 1.0 }, "way_points": [0, 1, 2] }, "geometry": { "type": "LineString", "coordinates": [[-84.3, 34.0], [-84.2, 34.1]] } }] }""")] // no per-leg totals
    public async Task An_unreadable_answer_means_no_road_route(string answer)
    {
        var handler = new StubHandler(() => StubHandler.Json(answer));

        Assert.Null(await Build(handler).GetRouteAsync(RoadSamples.ThreeWaypoints));
    }

    [Fact]
    public async Task An_answer_with_the_wrong_number_of_legs_is_not_used()
    {
        var handler = new StubHandler(() => StubHandler.Json(RoadSamples.OrsAnswer));

        // Four waypoints need three legs, but the answer only has two.
        GeoPoint[] four = [RoadSamples.Depot, RoadSamples.StopA, RoadSamples.StopA, RoadSamples.Depot];

        Assert.Null(await Build(handler).GetRouteAsync(four));
    }

    [Fact]
    public async Task A_timeout_means_no_road_route()
    {
        // HttpClient reports its own timeout as a cancelled task, even though the caller did not cancel.
        var handler = new StubHandler(() => throw new TaskCanceledException("timed out"));

        Assert.Null(await Build(handler).GetRouteAsync(RoadSamples.ThreeWaypoints));
    }

    [Fact]
    public async Task When_the_caller_cancels_that_is_passed_on_not_hidden()
    {
        var handler = new StubHandler(() => StubHandler.Json(RoadSamples.OrsAnswer));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Build(handler).GetRouteAsync(RoadSamples.ThreeWaypoints, cts.Token));
    }

    [Fact]
    public async Task Too_few_or_too_many_waypoints_never_reach_the_service()
    {
        var handler = new StubHandler(() => StubHandler.Json(RoadSamples.OrsAnswer));
        var router = Build(handler);

        var tooMany = Enumerable.Repeat(RoadSamples.Depot, OpenRouteServiceRoadRouter.MaxWaypoints + 1).ToList();

        Assert.Null(await router.GetRouteAsync([]));
        Assert.Null(await router.GetRouteAsync([RoadSamples.Depot]));
        Assert.Null(await router.GetRouteAsync(tooMany));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Stops_asking_once_the_apps_own_limit_is_reached()
    {
        var handler = new StubHandler(() => StubHandler.Json(RoadSamples.OrsAnswer));
        var router = Build(handler, perMinute: 2, perDay: 100);

        Assert.NotNull(await router.GetRouteAsync(RoadSamples.ThreeWaypoints));
        Assert.NotNull(await router.GetRouteAsync(RoadSamples.ThreeWaypoints));
        Assert.Null(await router.GetRouteAsync(RoadSamples.ThreeWaypoints));

        Assert.Equal(2, handler.Calls);
    }
}
