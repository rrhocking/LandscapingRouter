using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;

namespace LandscapingRouter.Tests;

public class CachingRoadRouterTests
{
    [Fact]
    public async Task The_same_day_is_only_looked_up_once()
    {
        var inner = new CountingRouter(RoadSamples.SomeRoute());
        var router = new CachingRoadRouter(inner, new ManualClock());

        var first = await router.GetRouteAsync(RoadSamples.ThreeWaypoints);
        var second = await router.GetRouteAsync(RoadSamples.ThreeWaypoints);

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Different_stops_are_looked_up_separately()
    {
        var inner = new CountingRouter(RoadSamples.SomeRoute(), RoadSamples.SomeRoute());
        var router = new CachingRoadRouter(inner, new ManualClock());
        GeoPoint[] other = [RoadSamples.Depot, new GeoPoint(34.1, -84.2), RoadSamples.Depot];

        await router.GetRouteAsync(RoadSamples.ThreeWaypoints);
        await router.GetRouteAsync(other);

        Assert.Equal(2, inner.Calls);
    }

    [Fact]
    public async Task A_good_answer_is_kept_for_hours_then_asked_for_again()
    {
        var clock = new ManualClock();
        var inner = new CountingRouter(RoadSamples.SomeRoute(), RoadSamples.SomeRoute());
        var router = new CachingRoadRouter(inner, clock);

        await router.GetRouteAsync(RoadSamples.ThreeWaypoints);
        clock.Advance(TimeSpan.FromHours(11));
        await router.GetRouteAsync(RoadSamples.ThreeWaypoints);
        Assert.Equal(1, inner.Calls);

        clock.Advance(TimeSpan.FromHours(2));
        await router.GetRouteAsync(RoadSamples.ThreeWaypoints);
        Assert.Equal(2, inner.Calls);
    }

    [Fact]
    public async Task A_failure_is_remembered_briefly_so_an_outage_is_not_hammered_but_is_retried_soon()
    {
        var clock = new ManualClock();
        var inner = new CountingRouter(null, RoadSamples.SomeRoute());
        var router = new CachingRoadRouter(inner, clock);

        Assert.Null(await router.GetRouteAsync(RoadSamples.ThreeWaypoints));
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Null(await router.GetRouteAsync(RoadSamples.ThreeWaypoints));
        Assert.Equal(1, inner.Calls);

        clock.Advance(TimeSpan.FromMinutes(3));
        Assert.NotNull(await router.GetRouteAsync(RoadSamples.ThreeWaypoints));
        Assert.Equal(2, inner.Calls);
    }
}
