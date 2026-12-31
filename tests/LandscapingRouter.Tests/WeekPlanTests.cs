using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public class CrewSplitterTests
{
    private static readonly GeoPoint Depot = new(0, 0);

    // A house at a compass angle (in degrees) from the depot, a little way out.
    private static Customer At(int id, double degrees, int minutes = 40) => new()
    {
        Id = id,
        Name = $"C{id}",
        Latitude = 0.1 * Math.Sin(degrees * Math.PI / 180),
        Longitude = 0.1 * Math.Cos(degrees * Math.PI / 180),
        ServiceMinutes = minutes
    };

    private static IReadOnlyList<IReadOnlyList<Customer>> Split(IReadOnlyList<Customer> stops, int crews) =>
        CrewSplitter.Split(stops, crews, Depot, c => c.ServiceMinutes);

    [Fact]
    public void No_houses_gives_one_empty_group_for_each_crew()
    {
        var groups = Split([], 3);

        Assert.Equal(3, groups.Count);
        Assert.All(groups, g => Assert.Empty(g));
    }

    [Fact]
    public void One_crew_gets_every_house()
    {
        var stops = new[] { At(1, 10), At(2, 100), At(3, 200) };

        var group = Assert.Single(Split(stops, 1));

        Assert.Equal(new[] { 1, 2, 3 }, group.Select(c => c.Id).OrderBy(id => id).ToArray());
    }

    [Fact]
    public void Equal_houses_are_shared_equally_and_each_crew_gets_a_neighbourhood()
    {
        // Six houses a sixty degrees apart round the depot, so each crew should get two that sit next to each other.
        var stops = Enumerable.Range(0, 6).Select(k => At(k + 1, k * 60 + 5)).ToList();

        var groups = Split(stops, 3);

        Assert.All(groups, g => Assert.Equal(2, g.Count));
        Assert.All(groups, g =>
        {
            var ids = g.Select(c => c.Id).OrderBy(id => id).ToArray();
            var neighbours = ids[1] - ids[0] == 1 || (ids[0] == 1 && ids[1] == 6);   // next door, counting round the circle
            Assert.True(neighbours, $"Crew group {string.Join(",", ids)} is not a neighbourhood.");
        });
    }

    [Fact]
    public void The_minutes_are_balanced_not_just_the_number_of_houses()
    {
        // One long visit and three short ones, in a fan so the order is clear.
        var stops = new[] { At(1, 10, 60), At(2, 20, 20), At(3, 30, 20), At(4, 40, 20) };

        var groups = Split(stops, 2);

        Assert.Equal(new[] { 1 }, groups[0].Select(c => c.Id).ToArray());
        Assert.Equal(new[] { 2, 3, 4 }, groups[1].Select(c => c.Id).ToArray());
        Assert.Equal(groups[0].Sum(c => c.ServiceMinutes), groups[1].Sum(c => c.ServiceMinutes));
    }

    [Fact]
    public void Fewer_houses_than_crews_fills_the_first_crews_only()
    {
        var groups = Split([At(1, 10), At(2, 200)], 3);

        Assert.Equal(3, groups.Count);
        Assert.Single(groups[0]);
        Assert.Single(groups[1]);
        Assert.Empty(groups[2]);
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(5, 3)]
    [InlineData(7, 3)]
    [InlineData(10, 4)]
    [InlineData(31, 3)]
    public void Every_house_is_used_once_and_every_crew_has_work_when_there_are_enough_houses(int houses, int crews)
    {
        var stops = Enumerable.Range(0, houses).Select(k => At(k + 1, (k * 37) % 360)).ToList();

        var groups = Split(stops, crews);

        Assert.Equal(crews, groups.Count);
        Assert.Equal(Enumerable.Range(1, houses).ToArray(), groups.SelectMany(g => g).Select(c => c.Id).OrderBy(id => id).ToArray());
        Assert.All(groups, g => Assert.NotEmpty(g));
        Assert.InRange(groups.Max(g => g.Count) - groups.Min(g => g.Count), 0, 1);   // equal minutes, so the counts differ by at most one
    }

    [Fact]
    public void The_same_houses_always_give_the_same_groups()
    {
        var stops = Enumerable.Range(0, 20).Select(k => At(k + 1, (k * 53) % 360)).ToList();

        var first = Split(stops, 3).Select(g => g.Select(c => c.Id).ToArray()).ToArray();
        var second = Split(stops.AsEnumerable().Reverse().ToList(), 3).Select(g => g.Select(c => c.Id).ToArray()).ToArray();

        Assert.Equal(first, second);   // the order the houses arrive in does not matter
    }

    [Fact]
    public void A_neighbourhood_that_straddles_the_compass_start_is_not_cut_in_two()
    {
        // Two tight groups of houses, one just either side of due east (0 degrees) and one on the far side.
        var stops = new[] { At(1, 350), At(2, 355), At(3, 5), At(4, 10), At(5, 170), At(6, 175), At(7, 185), At(8, 190) };

        var groups = Split(stops, 2);

        var east = groups.Single(g => g.Any(c => c.Id == 1)).Select(c => c.Id).OrderBy(id => id).ToArray();
        Assert.Equal(new[] { 1, 2, 3, 4 }, east);
    }
}

public class WeekPlannerCrewTests
{
    private static readonly DateOnly SecondWeekMonday = new(2026, 11, 9);

    [Fact]
    public void A_day_is_planned_across_the_crews_with_each_crews_stops_numbered_from_one()
    {
        var customers = Enumerable.Range(1, 6).Select(i => new Customer
        {
            Id = i,
            Name = $"C{i}",
            Frequency = VisitFrequency.Monthly,
            PreferredDay = DayOfWeek.Tuesday,   // Tuesday, 10 November, is in the second week of its month
            Latitude = 0.1 * Math.Sin(i * 60 * Math.PI / 180),
            Longitude = 0.1 * Math.Cos(i * 60 * Math.PI / 180),
            ServiceMinutes = 40
        }).ToList();
        var crews = new[] { new Crew { Id = 11 }, new Crew { Id = 12 }, new Crew { Id = 13 } };

        var visits = new WeekPlanner(new NearestNeighborRouteSolver())
            .PlanWeek(SecondWeekMonday, customers, crews, new GeoPoint(0, 0));

        Assert.Equal(6, visits.Count);
        Assert.All(visits, v => Assert.Equal(new DateOnly(2026, 11, 10), v.Date));
        foreach (var crew in crews)
        {
            var mine = visits.Where(v => v.CrewId == crew.Id).Select(v => v.Sequence).OrderBy(n => n).ToArray();
            Assert.Equal(new[] { 1, 2 }, mine);
        }
        Assert.Equal(customers.Select(c => c.Id).OrderBy(id => id).ToArray(), visits.Select(v => v.CustomerId).OrderBy(id => id).ToArray());
    }

    [Fact]
    public void A_day_with_nothing_due_has_no_visits()
    {
        var visits = new WeekPlanner(new NearestNeighborRouteSolver())
            .PlanWeek(SecondWeekMonday, [], [new Crew { Id = 1 }, new Crew { Id = 2 }], new GeoPoint(0, 0));

        Assert.Empty(visits);
    }
}

public class WeekOverviewTests
{
    private static readonly DateOnly Monday = new(2026, 12, 28);

    private static Visit V(DateOnly date, int crewId, string crewName, int customerId, int sequence) => new()
    {
        Date = date,
        CrewId = crewId,
        Crew = new Crew { Id = crewId, Name = crewName },
        CustomerId = customerId,
        Sequence = sequence
    };

    [Fact]
    public void Always_six_days_Monday_to_Saturday_even_when_nothing_is_planned()
    {
        var summary = WeekOverview.Build(Monday, [], _ => 30);

        Assert.Equal(6, summary.Days.Count);
        Assert.Equal(Monday, summary.Days[0].Date);
        Assert.Equal(Monday.AddDays(5), summary.Days[5].Date);
        Assert.All(summary.Days, d =>
        {
            Assert.False(d.IsPlanned);
            Assert.Empty(d.Crews);
        });
        Assert.Equal(0, summary.Houses);
    }

    [Fact]
    public void Houses_minutes_and_crews_are_added_up_for_each_day()
    {
        var tuesday = Monday.AddDays(1);
        var visits = new[]
        {
            V(tuesday, 2, "Crew 2", 3, 1),
            V(tuesday, 1, "Crew 1", 1, 1),
            V(tuesday, 1, "Crew 1", 2, 2),
            V(Monday.AddDays(3), 1, "Crew 1", 4, 1)
        };

        var summary = WeekOverview.Build(Monday, visits, v => v.CustomerId * 10);

        var day = summary.Days[1];
        Assert.True(day.IsPlanned);
        Assert.Equal(3, day.Houses);
        Assert.Equal(60, day.Minutes);   // 10 + 20 + 30
        Assert.Equal(
            new[] { new CrewShare(1, "Crew 1", 2, 30), new CrewShare(2, "Crew 2", 1, 30) },
            day.Crews.ToArray());

        Assert.Equal(1, summary.Days[3].Houses);
        Assert.Equal(40, summary.Days[3].Minutes);
        Assert.False(summary.Days[0].IsPlanned);
        Assert.Equal(4, summary.Houses);
        Assert.Equal(100, summary.Minutes);
    }

    [Fact]
    public void Visits_outside_the_week_are_ignored()
    {
        var visits = new[]
        {
            V(Monday.AddDays(-1), 1, "Crew 1", 1, 1),   // the Sunday before
            V(Monday.AddDays(6), 1, "Crew 1", 2, 1),    // the Sunday after
            V(Monday.AddDays(7), 1, "Crew 1", 3, 1)     // next Monday
        };

        var summary = WeekOverview.Build(Monday, visits, _ => 30);

        Assert.Equal(0, summary.Houses);
    }

    [Fact]
    public void A_visit_that_took_a_changed_time_counts_that_time()
    {
        var visits = new[] { V(Monday, 1, "Crew 1", 1, 1), V(Monday, 1, "Crew 1", 2, 2) };

        var summary = WeekOverview.Build(Monday, visits, v => v.CustomerId == 2 ? 75 : 30);

        Assert.Equal(105, summary.Days[0].Minutes);
        Assert.Equal(105, summary.Days[0].Crews.Single().Minutes);
    }
}

public class WeekLinkTests
{
    [Theory]
    [InlineData(2026, 12, 28, "week/2026-12-28")]   // Monday
    [InlineData(2026, 12, 31, "week/2026-12-28")]   // Thursday
    [InlineData(2027, 1, 2, "week/2026-12-28")]     // Saturday, in the next year
    [InlineData(2027, 1, 3, "week/2026-12-28")]     // Sunday belongs to the week before it
    public void A_week_link_always_points_at_that_weeks_Monday(int year, int month, int day, string expected) =>
        Assert.Equal(expected, MonthCalendar.WeekLink(new DateOnly(year, month, day)));

    [Fact]
    public void A_day_link_opens_the_week_on_that_days_tab() =>
        Assert.Equal("week/2026-12-28?day=2026-12-31", MonthCalendar.WeekDayLink(new DateOnly(2026, 12, 31)));
}

public sealed class WeekStorageTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-week-{Guid.NewGuid():N}.db");

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 11, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private async Task<ServiceProvider> BuildDemoAsync()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["App:Mode"] = "Demo",
            ["Database:Provider"] = "Sqlite",
            ["ConnectionStrings:Default"] = $"Data Source={_dbFile}"
        }).Build();

        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new FixedClock());
        services.AddInfrastructure(config);
        var sp = services.BuildServiceProvider();
        await sp.InitializeDatabaseAsync();
        return sp;
    }

    private static readonly DateOnly From = new(2026, 11, 9);    // the seeded Monday
    private static readonly DateOnly To = new(2026, 12, 5);

    [Fact]
    public async Task The_demo_splits_every_busy_day_between_the_three_crews_with_numbered_stops()
    {
        await using var sp = await BuildDemoAsync();
        var visits = await sp.GetRequiredService<IVisitRepository>().GetForRangeAsync(From, To);

        var busyDays = visits.GroupBy(v => v.Date).Where(d => d.Count() >= 3).ToList();
        Assert.NotEmpty(busyDays);

        foreach (var day in busyDays)
        {
            var byCrew = day.GroupBy(v => v.CrewId).ToList();
            Assert.Equal(3, byCrew.Count);                                              // 2 to 3 crews work, here all three
            Assert.InRange(byCrew.Max(c => c.Count()) - byCrew.Min(c => c.Count()), 0, 1); // balanced (equal time on site)
            Assert.All(byCrew, crew =>
                Assert.Equal(Enumerable.Range(1, crew.Count()).ToArray(), crew.Select(v => v.Sequence).OrderBy(n => n).ToArray()));
        }
    }

    [Fact]
    public async Task The_week_comes_back_with_customers_and_crews_in_date_crew_and_stop_order()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IVisitRepository>();

        var range = await repo.GetForRangeAsync(From, To);

        Assert.NotEmpty(range);
        Assert.All(range, v =>
        {
            Assert.NotNull(v.Customer);
            Assert.NotNull(v.Crew);
            Assert.InRange(v.Date, From, To);
        });
        var sorted = range.OrderBy(v => v.Date).ThenBy(v => v.CrewId).ThenBy(v => v.Sequence).Select(v => v.Id).ToArray();
        Assert.Equal(sorted, range.Select(v => v.Id).ToArray());

        // The same visits that the Day plan lists for each date.
        for (var day = From; day <= To; day = day.AddDays(1))
            Assert.Equal((await repo.GetForDateAsync(day)).Count, range.Count(v => v.Date == day));
    }

    [Fact]
    public async Task A_range_is_cut_at_both_ends()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IVisitRepository>();
        var wide = await repo.GetForRangeAsync(From, To);
        var busyDay = wide.GroupBy(v => v.Date).OrderByDescending(d => d.Count()).First().Key;

        var one = await repo.GetForRangeAsync(busyDay, busyDay);

        Assert.All(one, v => Assert.Equal(busyDay, v.Date));
        Assert.Equal(wide.Count(v => v.Date == busyDay), one.Count);
        Assert.Empty(await repo.GetForRangeAsync(new DateOnly(2030, 1, 1), new DateOnly(2030, 1, 31)));
    }

    [Fact]
    public async Task Saved_changes_can_be_read_for_a_whole_range_and_days_without_any_are_missing()
    {
        await using var sp = await BuildDemoAsync();
        var visits = sp.GetRequiredService<IVisitRepository>();
        var saved = sp.GetRequiredService<ISavedEditRepository>();
        var days = (await visits.GetCountsAsync(From, To)).Where(c => c.Value >= 1).Select(c => c.Key).OrderBy(d => d).ToList();
        var (first, second, untouched) = (days[0], days[1], days[2]);
        var firstCustomer = (await visits.GetForDateAsync(first)).First().CustomerId;
        var secondCustomer = (await visits.GetForDateAsync(second)).First().CustomerId;

        Assert.True(await saved.ReplaceAsync(first, [new SavedEdit(firstCustomer, 55, null)]));
        Assert.True(await saved.ReplaceAsync(second, [new SavedEdit(secondCustomer, null, "Side gate")]));

        var range = await saved.GetRangeAsync(From, To);

        Assert.Equal(2, range.Count);
        Assert.Equal(new SavedEdit(firstCustomer, 55, null), Assert.Single(range[first]));
        Assert.Equal(new SavedEdit(secondCustomer, null, "Side gate"), Assert.Single(range[second]));
        Assert.False(range.ContainsKey(untouched));
        Assert.Empty(await saved.GetRangeAsync(new DateOnly(2030, 1, 1), new DateOnly(2030, 1, 31)));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _dbFile, _dbFile + "-shm", _dbFile + "-wal" })
            if (File.Exists(f)) File.Delete(f);
    }
}
