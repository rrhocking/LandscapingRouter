using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LandscapingRouter.Infrastructure;

/// <summary>
/// Creates 150 demo customers and a few weeks of planned routes. Refuses to run outside Demo mode.
/// The first 30 sit on real public places (see <see cref="DemoPlaces"/>). The other 120 are clearly fake
/// "Sample customer" entries scattered around the middle of six more towns (see <see cref="SampleAreas"/>).
/// Schedules and notes are made up, and every stop takes the same time on site (see <see cref="ServiceTime"/>).
/// A fixed random seed means the demo looks identical every time.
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

    // The middle of each town (approximate, from public map data) and how far from it sample customers may land.
    // The radius is kept small so the points stay in built-up areas with roads close by. Vinings is smaller
    // because the Chattahoochee River runs close to its center.
    private sealed record SampleArea(string City, double Latitude, double Longitude, double RadiusKm);

    private const int SamplePerCity = 20;

    private static readonly SampleArea[] SampleAreas =
    [
        new("Marietta", 33.9526, -84.5499, 1.8),
        new("Kennesaw", 34.0234, -84.6155, 1.8),
        new("Vinings", 33.8651, -84.4660, 1.0),
        new("Buckhead", 33.8386, -84.3794, 1.8),
        new("Smyrna", 33.8839, -84.5144, 1.8),
        new("Cartersville", 34.1651, -84.7999, 1.8)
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

        foreach (var place in DemoPlaces.All)
            customers.Add(NewCustomer(customers.Count + 1, place.Name, place.Address, place.Kind, place.Latitude, place.Longitude, rng));

        foreach (var area in SampleAreas)
        {
            for (var n = 0; n < SamplePerCity; n++)
            {
                var (latitude, longitude) = Scatter(area, rng);
                customers.Add(NewCustomer(
                    customers.Count + 1,
                    $"Sample customer {customers.Count + 1:000}",
                    $"Sample address, {area.City}, GA",
                    null, latitude, longitude, rng));
            }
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

    private static Customer NewCustomer(int position, string name, string address, PlaceKind? kind,
        double latitude, double longitude, Random rng) => new()
    {
        Name = name,
        Address = address,
        Kind = kind,
        Latitude = latitude,
        Longitude = longitude,
        ServiceMinutes = ServiceTime.StandardMinutes, // the Demo shows the seasonal rule instead; see ServiceTime
        Notes = SampleNotes[rng.Next(SampleNotes.Length)],
        Frequency = FrequencyFor(position)
    };

    // A repeating pattern of 15 keeps the mix varied and the same at any size:
    // 7 every other week, 3 twice a month, 3 monthly, 2 one-time. With 150 customers that is 70, 30, 30 and 20.
    private static VisitFrequency FrequencyFor(int position) => ((position - 1) % 15) switch
    {
        <= 6 => VisitFrequency.EveryOtherWeek,
        <= 9 => VisitFrequency.TwiceMonthly,
        <= 12 => VisitFrequency.Monthly,
        _ => VisitFrequency.OneTime
    };

    // A random point within the area's radius. The square root spreads the points evenly over the disc
    // instead of bunching them at the center. One degree of latitude is about 111 km; a degree of longitude
    // shrinks with the cosine of the latitude.
    private static (double Latitude, double Longitude) Scatter(SampleArea area, Random rng)
    {
        var distanceKm = area.RadiusKm * Math.Sqrt(rng.NextDouble());
        var bearing = rng.NextDouble() * 2 * Math.PI;
        var latitude = area.Latitude + distanceKm * Math.Cos(bearing) / 111.0;
        var longitude = area.Longitude + distanceKm * Math.Sin(bearing) / (111.32 * Math.Cos(area.Latitude * Math.PI / 180));
        return (Math.Round(latitude, 5), Math.Round(longitude, 5));
    }
}
