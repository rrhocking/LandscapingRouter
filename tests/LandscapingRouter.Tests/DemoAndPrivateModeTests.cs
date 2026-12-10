using LandscapingRouter.Application;
using LandscapingRouter.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LandscapingRouter.Tests;

public sealed class DemoAndPrivateModeTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-test-{Guid.NewGuid():N}.db");

    // A clock frozen on Wednesday 11 November 2026, so the tests never depend on today's date.
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 11, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private ServiceProvider Build(string mode, string provider = "Sqlite", string? showStreetMap = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["App:Mode"] = mode,
            ["Database:Provider"] = provider,
            ["App:ShowStreetMap"] = showStreetMap,
            ["ConnectionStrings:Default"] = provider == "Sqlite" ? $"Data Source={_dbFile}" : "Server=ignored;Database=ignored"
        }).Build();

        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new FixedClock());
        services.AddInfrastructure(config);
        return services.BuildServiceProvider();
    }

    private static async Task<int> CountCustomers(ServiceProvider sp)
    {
        await using var db = await sp.GetRequiredService<IDbContextFactory<RoutingDbContext>>().CreateDbContextAsync();
        return await db.Customers.CountAsync();
    }

    [Theory]
    [InlineData("Demo", null, true)]         // on by default in every mode
    [InlineData("Private", null, true)]
    [InlineData("Private", "false", false)]  // only an explicit false turns it off
    [InlineData("Demo", "false", false)]
    [InlineData("Private", "true", true)]
    [InlineData("Private", "banana", true)]  // an unreadable value keeps the default
    public void Street_map_is_on_by_default_and_only_an_explicit_false_turns_it_off(string mode, string? setting, bool expected)
    {
        using var sp = Build(mode, showStreetMap: setting);

        Assert.Equal(expected, sp.GetRequiredService<IOptions<AppOptions>>().Value.ShowStreetMap);
    }

    [Fact]
    public void Demo_mode_refuses_a_non_sqlite_database()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Build("Demo", "SqlServer"));
        Assert.Contains("SQLite", ex.Message);
    }

    [Fact]
    public async Task Demo_mode_seeds_150_customers_and_visits()
    {
        await using var sp = Build("Demo");
        await sp.InitializeDatabaseAsync();

        Assert.Equal(150, await CountCustomers(sp));

        // Collect the four planned weeks (Monday 9 Nov to Friday 4 Dec 2026) rather than relying on one weekday.
        var repository = sp.CreateScope().ServiceProvider.GetRequiredService<IVisitRepository>();
        var visits = new List<LandscapingRouter.Domain.Visit>();
        for (var day = new DateOnly(2026, 11, 9); day <= new DateOnly(2026, 12, 4); day = day.AddDays(1))
            visits.AddRange(await repository.GetForDateAsync(day));

        Assert.NotEmpty(visits);
        Assert.All(visits, v => Assert.NotNull(v.Customer));

        // No day may be longer than the road routing service accepts (50 stops), or that day's map would
        // quietly fall back to straight lines.
        Assert.All(visits.GroupBy(v => v.Date), day => Assert.InRange(day.Count(), 1, 50));
    }

    [Fact]
    public async Task Demo_mode_seeds_30_real_public_places_and_120_clearly_fake_sample_customers()
    {
        await using var sp = Build("Demo");
        await sp.InitializeDatabaseAsync();

        await using var db = await sp.GetRequiredService<IDbContextFactory<RoutingDbContext>>().CreateDbContextAsync();
        var customers = await db.Customers.AsNoTracking().ToListAsync();

        Assert.Equal(customers.Count, customers.Select(c => c.Name).Distinct().Count());

        // The real public places keep their type (stored as text, read back as the enum)
        // and sit inside the Roswell, Alpharetta and Milton area.
        var places = customers.Where(c => c.Kind is not null).ToList();
        Assert.Equal(30, places.Count);
        Assert.All(places, c =>
        {
            Assert.InRange(c.Latitude, 34.00, 34.13);
            Assert.InRange(c.Longitude, -84.38, -84.25);
        });

        // The rest are made-up "Sample customer" entries, 20 in each of the six other towns,
        // inside the wider metro area and with no real name or address.
        var samples = customers.Where(c => c.Kind is null).ToList();
        Assert.Equal(120, samples.Count);
        Assert.All(samples, c =>
        {
            Assert.StartsWith("Sample customer ", c.Name);
            Assert.StartsWith("Sample address, ", c.Address);
            Assert.InRange(c.Latitude, 33.80, 34.20);
            Assert.InRange(c.Longitude, -84.85, -84.30);
        });
        foreach (var city in new[] { "Marietta", "Kennesaw", "Vinings", "Buckhead", "Smyrna", "Cartersville" })
            Assert.Equal(20, samples.Count(c => c.Address.Contains(city)));
    }

    [Fact]
    public async Task Demo_mode_keeps_the_mix_of_visit_frequencies()
    {
        await using var sp = Build("Demo");
        await sp.InitializeDatabaseAsync();

        await using var db = await sp.GetRequiredService<IDbContextFactory<RoutingDbContext>>().CreateDbContextAsync();
        var customers = await db.Customers.AsNoTracking().ToListAsync();

        Assert.Equal(70, customers.Count(c => c.Frequency == LandscapingRouter.Domain.VisitFrequency.EveryOtherWeek));
        Assert.Equal(30, customers.Count(c => c.Frequency == LandscapingRouter.Domain.VisitFrequency.TwiceMonthly));
        Assert.Equal(30, customers.Count(c => c.Frequency == LandscapingRouter.Domain.VisitFrequency.Monthly));
        Assert.Equal(20, customers.Count(c => c.Frequency == LandscapingRouter.Domain.VisitFrequency.OneTime));
    }

    [Fact]
    public async Task Demo_mode_resets_to_the_same_data_on_every_start()
    {
        await using (var first = Build("Demo")) await first.InitializeDatabaseAsync();
        await using var second = Build("Demo");
        await second.InitializeDatabaseAsync();

        Assert.Equal(150, await CountCustomers(second));
    }

    [Fact]
    public async Task Private_mode_never_seeds_anything()
    {
        await using var sp = Build("Private");
        await sp.InitializeDatabaseAsync();

        Assert.Equal(0, await CountCustomers(sp));
    }

    [Fact]
    public async Task Missing_mode_defaults_to_private()
    {
        await using var sp = Build("");
        await sp.InitializeDatabaseAsync();

        Assert.Equal(0, await CountCustomers(sp));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools(); // release the file lock so Windows lets us delete it
        foreach (var f in new[] { _dbFile, _dbFile + "-shm", _dbFile + "-wal" })
            if (File.Exists(f)) File.Delete(f);
    }
}
