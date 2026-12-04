using System.Globalization;
using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace LandscapingRouter.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var mode = Enum.TryParse<AppMode>(config["App:Mode"], ignoreCase: true, out var parsed)
            ? parsed
            : AppMode.Private; // fail safe: unknown or missing means "real data, never seed"

        var provider = config["Database:Provider"] ?? "Sqlite";
        var connectionString = config.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");

        // Safety guard: fake demo data must never be pointed at a real database.
        if (mode == AppMode.Demo && !provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Demo mode must use SQLite so fake data can never touch a real database.");

        // Optional: where the crew's day starts. Falls back to the default if missing or not a number.
        var defaultDepot = new AppOptions().Depot;
        var depot = new GeoPoint(
            double.TryParse(config["App:DepotLatitude"], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ? lat : defaultDepot.Latitude,
            double.TryParse(config["App:DepotLongitude"], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ? lon : defaultDepot.Longitude);

        // Optional: the street map. Missing or unreadable means "follow the mode": on for the public demo
        // (public places only), off for Private (real customers) unless someone deliberately turns it on.
        var showStreetMap = bool.TryParse(config["App:ShowStreetMap"], out var map) ? map : mode == AppMode.Demo;

        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(
            new AppOptions { Mode = mode, Depot = depot, ShowStreetMap = showStreetMap }));
        services.TryAddSingleton(TimeProvider.System); // tests can register a fixed clock first

        // The one line that swaps databases: everything else depends only on the repository interfaces.
        services.AddDbContextFactory<RoutingDbContext>(options =>
        {
            switch (provider.ToLowerInvariant())
            {
                case "sqlite": options.UseSqlite(connectionString); break;
                case "sqlserver": options.UseSqlServer(connectionString); break;
                default: throw new InvalidOperationException($"Unknown database provider '{provider}'.");
            }
        });

        services.AddScoped<ICustomerRepository, EfCustomerRepository>();
        services.AddScoped<IVisitRepository, EfVisitRepository>();
        services.AddSingleton<IRouteSolver, NearestNeighborRouteSolver>();
        services.AddSingleton<WeekPlanner>();
        services.AddScoped<DemoDataSeeder>();

        return services;
    }

    /// <summary>Creates the database if needed. In Demo mode it is wiped and re-seeded on every start.</summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<RoutingDbContext>>();
        var mode = scope.ServiceProvider.GetRequiredService<IOptions<AppOptions>>().Value.Mode;

        await using var db = await factory.CreateDbContextAsync(ct);

        if (mode == AppMode.Demo)
        {
            await db.Database.EnsureDeletedAsync(ct);
            await db.Database.EnsureCreatedAsync(ct);
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync(ct);
        }
        else
        {
            // Version one only. Real deployments should switch to EF Core migrations so schema
            // changes can be applied to existing customer data safely.
            await db.Database.EnsureCreatedAsync(ct);
        }
    }
}
