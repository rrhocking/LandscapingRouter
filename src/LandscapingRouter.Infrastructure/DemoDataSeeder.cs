using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LandscapingRouter.Infrastructure;

/// <summary>
/// Creates demo customers and a few weeks of planned routes. Refuses to run outside Demo mode.
/// The customers sit on real public places (see <see cref="DemoPlaces"/>); their schedules, visit lengths
/// and notes are made up. A fixed random seed means the demo looks identical every time.
/// </summary>
public sealed class DemoDataSeeder(
    IDbContextFactory<RoutingDbContext> factory,
    IOptions<AppOptions> options,
    TimeProvider clock,
    WeekPlanner planner)
{
    private static readonly string[] SampleNotes =
    [
        "Gate code needed (sample)",
        "Dog in yard, call first (sample)",
        "Prefers mornings (sample)",
        "Edge the walkway (sample)",
        null!, null!, null!
    ];

    public async Task SeedAsync(CancellationToken ct = default)
    {
        if (options.Value.Mode != AppMode.Demo)
            throw new InvalidOperationException("Demo data can only be seeded in Demo mode.");

        await using var db = await factory.CreateDbContextAsync(ct);
        if (await db.Customers.AnyAsync(ct)) return;

        var depot = options.Value.Depot;
        var monday = StartOfWeek(DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
        var customers = BuildCustomers(monday);
        var crew = new Crew { Name = "Crew 1", Size = 2 };

        db.Customers.AddRange(customers);
        db.Crews.Add(crew);
        await db.SaveChangesAsync(ct); // saves first, so the database assigns the ids the visits need

        for (var week = 0; week < 4; week++)
            db.Visits.AddRange(planner.PlanWeek(monday.AddDays(7 * week), customers, crew, depot));

        await db.SaveChangesAsync(ct);
    }

    public static DateOnly StartOfWeek(DateOnly date)
    {
        var daysSinceMonday = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-daysSinceMonday);
    }

    private static List<Customer> BuildCustomers(DateOnly monday)
    {
        var rng = new Random(42);
        var customers = new List<Customer>();

        for (var i = 1; i <= DemoPlaces.All.Count; i++)
        {
            var place = DemoPlaces.All[i - 1];
            customers.Add(new Customer
            {
                Name = place.Name,
                Address = place.Address,
                Kind = place.Kind,
                Latitude = place.Latitude,
                Longitude = place.Longitude,
                ServiceMinutes = 20 + 5 * rng.Next(0, 9),
                Notes = SampleNotes[rng.Next(SampleNotes.Length)],
                Frequency = i switch
                {
                    <= 14 => VisitFrequency.EveryOtherWeek,
                    <= 20 => VisitFrequency.TwiceMonthly,
                    <= 26 => VisitFrequency.Monthly,
                    _ => VisitFrequency.OneTime
                }
            });
        }

        // Group repeat customers into weekday zones by longitude, so each day's stops are near each other.
        var repeat = customers.Where(c => c.Frequency != VisitFrequency.OneTime)
                              .OrderBy(c => c.Longitude).ToList();
        for (var i = 0; i < repeat.Count; i++)
            repeat[i].PreferredDay = (DayOfWeek)(1 + i * 5 / repeat.Count); // Monday = 1 ... Friday = 5

        foreach (var oneTime in customers.Where(c => c.Frequency == VisitFrequency.OneTime))
            oneTime.OneTimeDate = monday.AddDays(rng.Next(0, 10));

        return customers;
    }
}
