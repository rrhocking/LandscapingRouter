using System.Net;
using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace LandscapingRouter.Tests;

public class DirectionsLanguageTests
{
    private const string SpanishAnswer = """
        {
          "type": "FeatureCollection",
          "features": [{
            "type": "Feature",
            "properties": {
              "segments": [
                { "distance": 1500.0, "duration": 120.0, "steps": [
                  { "distance": 900.0, "duration": 70.0, "instruction": "Dirígete al norte por Main St" },
                  { "distance": 600.0, "duration": 50.0, "instruction": "Gira a la izquierda en Oak Ave" },
                  { "distance": 0.0, "duration": 0.0, "instruction": "Has llegado a tu destino" }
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

    private static OpenRouteServiceRoadRouter Build(StubHandler handler, int perDay = 100) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://ors.example.test/") },
            "test-key-123",
            new RequestBudget(100, perDay, new ManualClock()),
            NullLogger<OpenRouteServiceRoadRouter>.Instance);

    [Fact]
    public async Task TheSpanishRequestAsksTheServiceForSpanishAndTheEnglishOneDoesNot()
    {
        var english = new StubHandler(() => StubHandler.Json(RoadSamples.OrsAnswerWithSteps));
        await Build(english).GetRouteAsync(RoadSamples.ThreeWaypoints);
        Assert.DoesNotContain("language", english.Body);

        var spanish = new StubHandler(() => StubHandler.Json(SpanishAnswer));
        var steps = await Build(spanish).GetSpanishStepsAsync(RoadSamples.ThreeWaypoints);

        Assert.Contains("\"language\":\"es\"", spanish.Body);
        Assert.NotNull(steps);
        Assert.Equal(2, steps.Count);
        Assert.Equal("Gira a la izquierda en Oak Ave", steps[0][1].Instruction);
        Assert.Empty(steps[1]);
    }

    [Fact]
    public async Task SpanishStepsAreNullWhenTheServiceFailsOrTheBudgetIsUsedUp()
    {
        var failing = new StubHandler(() => StubHandler.Json("{}", HttpStatusCode.InternalServerError));
        Assert.Null(await Build(failing).GetSpanishStepsAsync(RoadSamples.ThreeWaypoints));

        var ok = new StubHandler(() => StubHandler.Json(RoadSamples.OrsAnswerWithSteps));
        var limited = Build(ok, perDay: 1);
        Assert.NotNull(await limited.GetRouteAsync(RoadSamples.ThreeWaypoints));
        Assert.Null(await limited.GetSpanishStepsAsync(RoadSamples.ThreeWaypoints)); // the second request counts too
        Assert.Equal(1, ok.Calls);
    }

    private sealed class SpanishCounter : IRoadRouter
    {
        public int SpanishCalls { get; private set; }

        public Task<RoadRoute?> GetRouteAsync(IReadOnlyList<GeoPoint> waypoints, CancellationToken ct = default) =>
            Task.FromResult<RoadRoute?>(null);

        public Task<IReadOnlyList<IReadOnlyList<RoadStep>>?> GetSpanishStepsAsync(IReadOnlyList<GeoPoint> waypoints, CancellationToken ct = default)
        {
            SpanishCalls++;
            IReadOnlyList<IReadOnlyList<RoadStep>> steps = [[new RoadStep("Gira a la izquierda", 0.5)], []];
            return Task.FromResult<IReadOnlyList<IReadOnlyList<RoadStep>>?>(steps);
        }
    }

    [Fact]
    public async Task TheSameDayIsNotAskedForInSpanishTwice()
    {
        var inner = new SpanishCounter();
        var cache = new CachingRoadRouter(inner, new ManualClock());

        await cache.GetSpanishStepsAsync(RoadSamples.ThreeWaypoints);
        await cache.GetSpanishStepsAsync(RoadSamples.ThreeWaypoints);

        Assert.Equal(1, inner.SpanishCalls);
    }

    [Fact]
    public async Task ARouterWithNoSpanishSupportGivesNoAnswer()
    {
        IRoadRouter router = new NoRoadRouter();

        Assert.Null(await router.GetSpanishStepsAsync(RoadSamples.ThreeWaypoints));
    }

    [Fact]
    public void LegsCarrySpanishStepsWhenTheRouteHasThemAndNoneOtherwise()
    {
        var stop = new Customer { Id = 1, Name = "Library", Address = "1 Main St", Latitude = 34.04, Longitude = -84.34 };
        IReadOnlyList<IReadOnlyList<RoadStep>> english = [[new RoadStep("Turn left", 0.5)], []];
        IReadOnlyList<IReadOnlyList<RoadStep>> spanish = [[new RoadStep("Gira a la izquierda", 0.5)], []];
        var route = RoadSamples.SomeRoute() with { LegSteps = english };

        var before = DayDirections.Build(RoadSamples.Depot, [stop], route);
        var after = DayDirections.Build(RoadSamples.Depot, [stop], route with { LegStepsSpanish = spanish });

        Assert.False(route.HasSpanish);
        Assert.Empty(before[0].StepsSpanish!);
        Assert.Equal("Turn left", after[0].Steps[0].Instruction);
        Assert.Equal("Gira a la izquierda", after[0].StepsSpanish![0].Instruction);
        Assert.True((route with { LegStepsSpanish = spanish }).HasSpanish);
        Assert.False((route with { LegStepsSpanish = [[]] }).HasSpanish); // wrong number of legs is not trusted
    }

    [Theory]
    [InlineData("English", DirectionsLanguage.English)]
    [InlineData("Spanish", DirectionsLanguage.Spanish)]
    [InlineData("Both", DirectionsLanguage.Both)]
    [InlineData("fr", DirectionsLanguage.English)]
    [InlineData("99", DirectionsLanguage.English)]
    [InlineData("<script>", DirectionsLanguage.English)]
    [InlineData("", DirectionsLanguage.English)]
    [InlineData(null, DirectionsLanguage.English)]
    public void OnlyTheThreeChoicesAreAccepted(string? typed, DirectionsLanguage expected) =>
        Assert.Equal(expected, DirectionsLanguages.Parse(typed));

    [Fact]
    public void OnlySpanishAndBothNeedTheSecondRequest()
    {
        Assert.False(DirectionsLanguage.English.NeedsSpanish());
        Assert.True(DirectionsLanguage.Spanish.NeedsSpanish());
        Assert.True(DirectionsLanguage.Both.NeedsSpanish());
    }
}
