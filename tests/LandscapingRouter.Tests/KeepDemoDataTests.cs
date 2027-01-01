using LandscapingRouter.Application;
using LandscapingRouter.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public sealed class KeepDemoDataTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-keep-{Guid.NewGuid():N}.db");

    private async Task<ServiceProvider> StartAsync(bool keep)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["App:Mode"] = "Demo",
            ["App:KeepDemoData"] = keep ? "true" : "false",
            ["Database:Provider"] = "Sqlite",
            ["ConnectionStrings:Default"] = $"Data Source={_dbFile}"
        }).Build();

        var services = new ServiceCollection();
        services.AddInfrastructure(config);
        var sp = services.BuildServiceProvider();
        await sp.InitializeDatabaseAsync();
        return sp;
    }

    private static async Task<string> FirstCustomerNameAsync(ServiceProvider sp)
    {
        await using var db = await sp.GetRequiredService<IDbContextFactory<RoutingDbContext>>().CreateDbContextAsync();
        return (await db.Customers.OrderBy(c => c.Id).FirstAsync()).Name;
    }

    private static async Task RenameFirstCustomerAsync(ServiceProvider sp, string name)
    {
        await using var db = await sp.GetRequiredService<IDbContextFactory<RoutingDbContext>>().CreateDbContextAsync();
        (await db.Customers.OrderBy(c => c.Id).FirstAsync()).Name = name;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ByDefaultTheDemoStartsFreshEveryTime()
    {
        string original;
        await using (var first = await StartAsync(keep: false))
        {
            original = await FirstCustomerNameAsync(first);
            await RenameFirstCustomerAsync(first, "Changed by hand");
        }

        await using var second = await StartAsync(keep: false);
        Assert.Equal(original, await FirstCustomerNameAsync(second));
    }

    [Fact]
    public async Task WhenKeptEditsSurviveARestart()
    {
        await using (var first = await StartAsync(keep: true))
            await RenameFirstCustomerAsync(first, "Changed by hand");

        await using var second = await StartAsync(keep: true);
        Assert.Equal("Changed by hand", await FirstCustomerNameAsync(second));
    }

    [Fact]
    public async Task ASavedDatabaseMissingATableIsUpgradedAndEditsAreKept()
    {
        await using (var first = await StartAsync(keep: true))
        {
            await RenameFirstCustomerAsync(first, "Changed by hand");
            await using var db = await first.GetRequiredService<IDbContextFactory<RoutingDbContext>>().CreateDbContextAsync();
            await db.Database.ExecuteSqlRawAsync("DROP TABLE VisitOutcomes"); // like a database made by an older version
        }

        await using var second = await StartAsync(keep: true);
        Assert.Equal("Changed by hand", await FirstCustomerNameAsync(second)); // nothing lost
        await using var check = await second.GetRequiredService<IDbContextFactory<RoutingDbContext>>().CreateDbContextAsync();
        Assert.False(await check.VisitOutcomes.AnyAsync()); // the missing table exists again and can be used
    }

    [Fact]
    public async Task ASavedDatabaseMissingAColumnGetsItAndEditsAreKept()
    {
        await using (var first = await StartAsync(keep: true))
        {
            await RenameFirstCustomerAsync(first, "Changed by hand");
            await using var db = await first.GetRequiredService<IDbContextFactory<RoutingDbContext>>().CreateDbContextAsync();
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE VisitOutcomes DROP COLUMN ActualMinutes");
        }

        await using var second = await StartAsync(keep: true);
        Assert.Equal("Changed by hand", await FirstCustomerNameAsync(second));
        await using var check = await second.GetRequiredService<IDbContextFactory<RoutingDbContext>>().CreateDbContextAsync();
        Assert.False(await check.VisitOutcomes.AnyAsync()); // reading the column that was added back works
    }

    [Fact]
    public async Task ASavedDatabaseThatCannotBeUpgradedIsResetInsteadOfBreaking()
    {
        await using (var first = await StartAsync(keep: true))
        {
            await RenameFirstCustomerAsync(first, "Changed by hand");
            await using var db = await first.GetRequiredService<IDbContextFactory<RoutingDbContext>>().CreateDbContextAsync();
            await db.Database.ExecuteSqlRawAsync("DROP TABLE Visits");
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE Visits (Other INTEGER)"); // key column missing: not fixable
        }

        await using var second = await StartAsync(keep: true);
        Assert.NotEqual("Changed by hand", await FirstCustomerNameAsync(second));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _dbFile, _dbFile + "-wal", _dbFile + "-shm" })
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }
}
