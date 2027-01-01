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

            // A kept database from an older build is brought up to date by adding what the new build needs (new tables,
            // new columns), so settings and edits survive a deploy. Only if that cannot be done is it started fresh.
            if (keepData && await db.Database.CanConnectAsync(ct) && !await DatabaseMatchesModelAsync(db, ct))
            {
                if (await TryUpgradeSavedDatabaseAsync(db, ct) && await DatabaseMatchesModelAsync(db, ct))
                {
                    logger?.LogInformation("The saved Demo database was brought up to date with this version of the app. Your edits were kept.");
                }
                else
                {
                    logger?.LogWarning("The saved Demo database does not match this version of the app and could not be updated. It was reset and re-seeded.");
                    keepData = false;
                }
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

    /// <summary>
    /// Adds what an older saved Demo database is missing: whole tables (with their indexes) and new columns. Nothing is
    /// removed or changed, so the data already there is untouched. The shape to add comes from a throwaway in-memory
    /// database built from the app's own model, so the SQL is the app's own and never comes from a visitor.
    /// Returns false when it cannot be done safely (for example a missing key column), and the caller resets instead.
    /// </summary>
    private static async Task<bool> TryUpgradeSavedDatabaseAsync(RoutingDbContext db, CancellationToken ct)
    {
        try
        {
            await using var reference = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
            await reference.OpenAsync(ct);
            var options = new DbContextOptionsBuilder<RoutingDbContext>().UseSqlite(reference).Options;
            await using (var referenceDb = new RoutingDbContext(options))
                await referenceDb.Database.EnsureCreatedAsync(ct);

            var tables = new List<(string Name, string Sql)>();
            var indexes = new List<(string Name, string Sql)>();
            await using (var command = reference.CreateCommand())
            {
                command.CommandText = "SELECT type, name, sql FROM sqlite_master WHERE sql IS NOT NULL AND name NOT LIKE 'sqlite_%'";
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var item = (reader.GetString(1), reader.GetString(2));
                    if (reader.GetString(0) == "table") tables.Add(item);
                    else if (reader.GetString(0) == "index") indexes.Add(item);
                }
            }

            var savedIndexes = await db.Database
                .SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_master WHERE type = 'index'")
                .ToListAsync(ct);

            foreach (var (table, createSql) in tables)
            {
                var saved = await db.Database
                    .SqlQueryRaw<string>($"SELECT name AS Value FROM pragma_table_info('{table}')")
                    .ToListAsync(ct);

                if (saved.Count == 0)
                {
                    await db.Database.ExecuteSqlRawAsync(createSql, Array.Empty<object>(), ct); // a whole new table
                    continue;
                }

                await using var columns = reference.CreateCommand();
                columns.CommandText = $"SELECT name, type, \"notnull\", pk FROM pragma_table_info('{table}')";
                var missing = new List<(string Name, string Type, bool NotNull, bool Key)>();
                await using (var reader = await columns.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        if (!saved.Contains(reader.GetString(0), StringComparer.OrdinalIgnoreCase))
                            missing.Add((reader.GetString(0), reader.GetString(1), reader.GetInt32(2) == 1, reader.GetInt32(3) > 0));
                    }
                }

                foreach (var column in missing)
                {
                    if (column.Key)
                        return false; // a key column cannot be added to a table that already has rows

                    var isNumber = column.Type.ToUpperInvariant() is "INTEGER" or "REAL" or "NUMERIC";
                    var fill = column.NotNull ? " NOT NULL DEFAULT " + (isNumber ? "0" : "''") : "";
                    await db.Database.ExecuteSqlRawAsync($"ALTER TABLE \"{table}\" ADD COLUMN \"{column.Name}\" {column.Type}{fill}", Array.Empty<object>(), ct);
                }
            }

            foreach (var (name, sql) in indexes)
            {
                if (!savedIndexes.Contains(name, StringComparer.OrdinalIgnoreCase))
                    await db.Database.ExecuteSqlRawAsync(sql, Array.Empty<object>(), ct);
            }

            return true;
        }
        catch (Exception)
        {
            return false; // whatever went wrong, the safe answer is to start fresh
        }
    }
}
