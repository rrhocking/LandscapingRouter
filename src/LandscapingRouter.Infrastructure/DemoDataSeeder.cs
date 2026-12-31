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
        var crew2 = new Crew { Name = "Crew 2", Size = 3 };
        var crew3 = new Crew { Name = "Crew 3", Size = 3 };

        db.Customers.AddRange(customers);
        db.Crews.AddRange(crew, crew2, crew3);
        await db.SaveChangesAsync(ct); // saves first, so the database assigns the ids the visits need

        for (var week = 0; week < 4; week++)
            db.Visits.AddRange(planner.PlanWeek(monday.AddDays(7 * week), customers, [crew, crew2, crew3], depot));

        var employees = BuildEmployees(crew.Id);
        db.Employees.AddRange(employees);
        db.CrewProfiles.AddRange(
            new CrewProfile { CrewId = crew.Id, Color = "green", Notes = "Residential mowing and edging (sample)" },
            new CrewProfile { CrewId = crew2.Id, Color = "blue", Notes = "Commercial properties (sample)" },
            new CrewProfile { CrewId = crew3.Id, Color = "orange", Notes = "Irrigation and seasonal work (sample)" });

        await db.SaveChangesAsync(ct);

        // One sample stop is marked as placed by hand, so the marker can be seen on the Week plan (Crew 2, first day of the first week).
        var sampleStop = db.Visits.Local
            .Where(v => v.CrewId == crew2.Id)
            .OrderBy(v => v.Date).ThenBy(v => v.Sequence)
            .FirstOrDefault();
        if (sampleStop is not null)
        {
            db.HandPlacedStops.Add(new HandPlacedStop { Date = sampleStop.Date, CustomerId = sampleStop.CustomerId });
            await db.SaveChangesAsync(ct);
        }

        // The employees now have ids, so this and next week's crews can be filled in.
        db.CrewAssignments.AddRange(BuildAssignments(monday, [crew, crew2, crew3], employees));
        await db.SaveChangesAsync(ct);
    }

    // The 15 made-up employees. Names are puns, phone numbers are in the 555-01xx range that is reserved for fiction,
    // and emails are at example.com, which is reserved for examples, so none of it can belong to a real person.
    // There is no pay or other money information, on purpose.
    private sealed record SampleEmployee(string First, string Last, string Title, string? Note, bool Active = true);

    private static readonly SampleEmployee[] SampleEmployees =
    [
        new("Moe", "Lawns", JobTitles.CrewLead, "Runs the morning crew (sample)"),
        new("Terry", "Firma", JobTitles.CrewLead, "Pesticide applicator license (sample)"),
        new("Lynn", "Mower", JobTitles.MowerOperator, "Drives the zero-turn (sample)"),
        new("Chip", "Mulch", JobTitles.MowerOperator, null),
        new("Cliff", "Edger", JobTitles.MowerOperator, "Best edging in the county (sample)"),
        new("Barry", "Dirtman", JobTitles.MowerOperator, null),
        new("Reed", "Weeders", JobTitles.Laborer, null),
        new("Forrest", "Greene", JobTitles.Laborer, "Tree trimming certified (sample)"),
        new("Sandy", "Gravel", JobTitles.Laborer, "Seasonal, returns in spring (sample)", Active: false),
        new("Basil", "Rake", JobTitles.Laborer, "Moved away (sample)", Active: false),
        new("Daisy", "Chainsaw", JobTitles.Laborer, null),
        new("Rose", "Bush", JobTitles.IrrigationTech, "Sprinkler repair specialist (sample)"),
        new("Ivy", "Greenthumb", JobTitles.IrrigationTech, null),
        new("Willow", "Trimmer", JobTitles.IrrigationTech, null),
        new("Heather", "Hedges", JobTitles.IrrigationTech, "Drip line installs (sample)")
    ];

    // Fixed dates, so the demo is the same every time.
    private static readonly DateOnly[] HireDates =
    [
        new(2016, 3, 7), new(2018, 5, 14), new(2019, 3, 4), new(2021, 6, 21), new(2022, 4, 11),
        new(2023, 8, 2), new(2020, 2, 17), new(2017, 9, 25), new(2024, 3, 18), new(2019, 10, 7),
        new(2025, 4, 7), new(2018, 7, 9), new(2022, 9, 12), new(2024, 5, 20), new(2021, 2, 8)
    ];

    private static List<Employee> BuildEmployees(int crewId)
    {
        var employees = new List<Employee>();
        for (var i = 0; i < SampleEmployees.Length; i++)
        {
            var sample = SampleEmployees[i];
            var number = i + 1;

            employees.Add(new Employee
            {
                FirstName = sample.First,
                LastName = sample.Last,
                JobTitle = sample.Title,
                Phone = $"404-555-01{number:00}",
                Email = $"{sample.First}.{sample.Last}@example.com".ToLowerInvariant(),
                HireDate = HireDates[i],
                Active = sample.Active,
                Notes = sample.Note,
                // Crew 1 has two people, matching its size. Everyone else is not on a crew yet.
                CrewId = i is 0 or 2 ? crewId : null,
                Availability = AvailabilityFor(i)
            });
        }

        return employees;
    }

    // For this week and next, Monday to Saturday: each day's active, available employees fill the crews in turn up to
    // each crew's size. People whose usual crew is Crew 1 go first, so Crew 1 keeps its own people.
    private static List<CrewAssignment> BuildAssignments(DateOnly monday, IReadOnlyList<Crew> crews, IReadOnlyList<Employee> employees)
    {
        var result = new List<CrewAssignment>();
        for (var week = 0; week < 2; week++)
        {
            for (var offset = 0; offset < 6; offset++)
            {
                var day = monday.AddDays(7 * week + offset);
                var available = employees
                    .Where(e => e.Active && e.Availability.Any(a => a.Day == day.DayOfWeek))
                    .OrderBy(e => e.CrewId == crews[0].Id ? 0 : 1).ThenBy(e => e.EmployeeId)
                    .ToList();

                var next = 0;
                foreach (var crew in crews)
                {
                    for (var seat = 0; seat < crew.Size && next < available.Count; seat++, next++)
                        result.Add(new CrewAssignment { Date = day, EmployeeId = available[next].EmployeeId, CrewId = crew.Id });
                }
            }
        }

        return result;
    }

    // Four typical weekly patterns, handed out in turn.
    private static List<EmployeeAvailability> AvailabilityFor(int index)
    {
        static EmployeeAvailability Window(DayOfWeek day, int startHour, int startMinute, int endHour, int endMinute) =>
            new() { Day = day, Start = new TimeOnly(startHour, startMinute), End = new TimeOnly(endHour, endMinute) };

        DayOfWeek[] weekdays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

        return (index % 4) switch
        {
            0 => weekdays.Select(d => Window(d, 7, 0, 15, 30)).ToList(),                                   // Mon-Fri days
            1 => weekdays.Take(4).Select(d => Window(d, 7, 0, 15, 30))                                      // Mon-Thu plus a Saturday morning
                    .Append(Window(DayOfWeek.Saturday, 8, 0, 12, 0)).ToList(),
            2 => new[] { DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday }
                    .Select(d => Window(d, 8, 0, 16, 0)).ToList(),                                          // Tue-Sat
            _ => new[] { DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday }
                    .Select(d => Window(d, 7, 0, 15, 0)).ToList()                                           // Mon, Wed, Fri
        };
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
