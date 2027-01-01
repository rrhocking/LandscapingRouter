using System.Globalization;
using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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

        // Optional: the street map. On by default in every mode. Only an explicit false turns it off;
        // a missing or unreadable value keeps it on.
        var showStreetMap = !bool.TryParse(config["App:ShowStreetMap"], out var map) || map;

        // Optional, Demo only: keep the Demo database between starts. Off unless explicitly set to true.
        var keepDemoData = bool.TryParse(config["App:KeepDemoData"], out var keep) && keep;

        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(
            new AppOptions { Mode = mode, Depot = depot, ShowStreetMap = showStreetMap, KeepDemoData = keepDemoData }));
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
        services.AddScoped<IEmployeeRepository, EfEmployeeRepository>();
        services.AddScoped<ICrewRepository, EfCrewRepository>();
        services.AddScoped<ISavedEditRepository, EfSavedEditRepository>();
        services.AddScoped<IPlanStatusRepository, EfPlanStatusRepository>();
        services.AddScoped<IStopMoveRepository, EfStopMoveRepository>();
        services.AddScoped<IOutcomeRepository, EfOutcomeRepository>();
        services.AddScoped<ICrewMemberRepository, EfCrewMemberRepository>();
        services.AddScoped<IProposalWriter, EfProposalWriter>();
        services.AddSingleton<ProposalEngine>();
        services.AddScoped<ProposalService>();
        services.AddSingleton<IRouteSolver, NearestNeighborRouteSolver>();
        AddRoadRouting(services, config, mode);
        services.AddSingleton<WeekPlanner>();
        services.AddScoped<DemoDataSeeder>();

        return services;
    }

    // Road routing sends the stops' coordinates to an outside service (openrouteservice.org), so it is deliberately narrow:
    // - Demo mode only. Private mode never gets it, even if a key is set, so real customer locations are never sent out.
    // - Off unless a key is configured (RoadRouting:ApiKey, set as the environment variable RoadRouting__ApiKey).
    // - Only over https. Anything else keeps the safe default: the app draws straight lines.
    private static void AddRoadRouting(IServiceCollection services, IConfiguration config, AppMode mode)
    {
        var apiKey = config["RoadRouting:ApiKey"];
        var baseUrl = config["RoadRouting:BaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl))
            baseUrl = "https://api.heigit.org/openrouteservice/";

        if (mode != AppMode.Demo
            || string.IsNullOrWhiteSpace(apiKey)
            || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            services.AddSingleton<IRoadRouter, NoRoadRouter>();
            return;
        }

        var address = new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");

        services.AddSingleton<IRoadRouter>(sp =>
        {
            // One long-lived client, with connections recycled every two minutes so DNS changes are picked up.
            var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
            {
                BaseAddress = address,
                Timeout = TimeSpan.FromSeconds(8)
            };

            var clock = sp.GetRequiredService<TimeProvider>();
            var logger = sp.GetService<ILogger<OpenRouteServiceRoadRouter>>() ?? NullLogger<OpenRouteServiceRoadRouter>.Instance;

            // Stay well under the free plan (40 a minute, 2,000 a day).
            var budget = new RequestBudget(perMinute: 20, perDay: 1500, clock);

            return new CachingRoadRouter(new OpenRouteServiceRoadRouter(http, apiKey.Trim(), budget, logger), clock);
        });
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
            var keepData = scope.ServiceProvider.GetRequiredService<IOptions<AppOptions>>().Value.KeepDemoData;
            var logger = scope.ServiceProvider.GetService<ILoggerFactory>()?.CreateLogger("LandscapingRouter.Database");

            // Keeping the Demo database only works when it matches this version of the app. Otherwise start fresh.
            if (keepData && await db.Database.CanConnectAsync(ct) && !await DatabaseMatchesModelAsync(db, ct))
            {
                logger?.LogWarning("The saved Demo database does not match this version of the app. It was reset and re-seeded.");
                keepData = false;
            }

            if (!keepData)
                await db.Database.EnsureDeletedAsync(ct);

            await db.Database.EnsureCreatedAsync(ct);
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync(ct); // does nothing when customers exist
        }
        else
        {
            // Version one only. Real deployments should switch to EF Core migrations so schema
            // changes can be applied to existing customer data safely.
            await db.Database.EnsureCreatedAsync(ct);
        }
    }

    /// <summary>
    /// True when every table and column the app expects exists in the saved SQLite database. The names come from the
    /// app's own model (never from a user), so they are safe to put in the query text.
    /// </summary>
    private static async Task<bool> DatabaseMatchesModelAsync(RoutingDbContext db, CancellationToken ct)
    {
        foreach (var entity in db.Model.GetEntityTypes())
        {
            var table = entity.GetTableName();
            if (table is null)
                continue;

            var saved = await db.Database
                .SqlQueryRaw<string>($"SELECT name AS Value FROM pragma_table_info('{table}')")
                .ToListAsync(ct);
            if (saved.Count == 0)
                return false; // the table is missing

            var id = StoreObjectIdentifier.Table(table, entity.GetSchema());
            foreach (var property in entity.GetProperties())
            {
                var column = property.GetColumnName(id);
                if (column is not null && !saved.Contains(column, StringComparer.OrdinalIgnoreCase))
                    return false; // a column is missing
            }
        }

        return true;
    }
}
