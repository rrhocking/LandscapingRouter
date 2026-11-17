using LandscapingRouter.Application;
using LandscapingRouter.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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

    private ServiceProvider Build(string mode, string provider = "Sqlite")
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["App:Mode"] = mode,
            ["Database:Provider"] = provider,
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

    [Fact]
    public void Demo_mode_refuses_a_non_sqlite_database()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Build("Demo", "SqlServer"));
        Assert.Contains("SQLite", ex.Message);
    }

    [Fact]
    public async Task Demo_mode_seeds_customers_and_visits()
    {
        await using var sp = Build("Demo");
        await sp.InitializeDatabaseAsync();

        Assert.Equal(30, await CountCustomers(sp));

        // Collect the frozen week (Monday 9 Nov to Friday 13 Nov 2026) rather than relying on one weekday.
        var repository = sp.CreateScope().ServiceProvider.GetRequiredService<IVisitRepository>();
        var visits = new List<LandscapingRouter.Domain.Visit>();
        for (var day = new DateOnly(2026, 11, 9); day <= new DateOnly(2026, 11, 13); day = day.AddDays(1))
            visits.AddRange(await repository.GetForDateAsync(day));

        Assert.NotEmpty(visits);
        Assert.All(visits, v => Assert.NotNull(v.Customer));
    }

    [Fact]
    public async Task Demo_mode_resets_to_the_same_data_on_every_start()
    {
        await using (var first = Build("Demo")) await first.InitializeDatabaseAsync();
        await using var second = Build("Demo");
        await second.InitializeDatabaseAsync();

        Assert.Equal(30, await CountCustomers(second));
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
