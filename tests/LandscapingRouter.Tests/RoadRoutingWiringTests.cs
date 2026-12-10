using LandscapingRouter.Application;
using LandscapingRouter.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

// Road routing sends the stops' coordinates to an outside service, so these tests pin down exactly when it may be on.
public class RoadRoutingWiringTests
{
    private static IRoadRouter RouterFor(string mode, string? apiKey, string? baseUrl = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["App:Mode"] = mode,
            ["Database:Provider"] = "Sqlite",
            ["ConnectionStrings:Default"] = "Data Source=never-opened.db",
            ["RoadRouting:ApiKey"] = apiKey,
            ["RoadRouting:BaseUrl"] = baseUrl
        }).Build();

        var services = new ServiceCollection();
        services.AddInfrastructure(config);
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IRoadRouter>();
    }

    [Fact]
    public void Demo_mode_with_a_key_uses_road_routing()
    {
        Assert.IsType<CachingRoadRouter>(RouterFor("Demo", "some-key"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Demo_mode_without_a_key_stays_on_straight_lines(string? key)
    {
        Assert.IsType<NoRoadRouter>(RouterFor("Demo", key));
    }

    [Theory]
    [InlineData("Private")]
    [InlineData("SomethingUnknown")] // an unknown mode counts as Private
    public void Private_mode_never_uses_road_routing_even_when_a_key_is_set(string mode)
    {
        Assert.IsType<NoRoadRouter>(RouterFor(mode, "some-key"));
    }

    [Theory]
    [InlineData("http://api.openrouteservice.org/")]
    [InlineData("ftp://example.test/")]
    [InlineData("not a url")]
    public void A_base_address_that_is_not_https_is_refused(string baseUrl)
    {
        Assert.IsType<NoRoadRouter>(RouterFor("Demo", "some-key", baseUrl));
    }
}
