using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public class CrewRulesTests
{
    private static CrewForm Good() => new() { Name = "Crew 4", Size = "3", Color = "blue", Notes = "Hedges" };

    [Fact]
    public void A_good_form_is_accepted_and_cleaned()
    {
        var form = Good();
        form.Name = "  Crew\t4 ";

        var result = CrewRules.Validate(form, ["Crew 1"]);

        Assert.True(result.IsValid);
        Assert.Equal(new CrewUpdate("Crew4", 3, "blue", "Hedges"), result.Update);
    }

    [Fact]
    public void Empty_notes_are_saved_as_nothing()
    {
        var form = Good();
        form.Notes = "   ";

        Assert.Null(CrewRules.Validate(form, []).Update!.Notes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_name_is_required(string name)
    {
        var form = Good();
        form.Name = name;

        Assert.Contains("Crew name is required.", CrewRules.Validate(form, []).Errors);
    }

    [Fact]
    public void A_long_name_is_turned_down()
    {
        var form = Good();
        form.Name = new string('x', CrewRules.MaxNameLength + 1);

        Assert.Contains(CrewRules.Validate(form, []).Errors, e => e.StartsWith("Crew name can be at most"));
    }

    [Fact]
    public void Two_crews_cannot_share_a_name_even_in_different_case()
    {
        var form = Good();
        form.Name = "crew 1";

        Assert.Contains("Another crew already has that name.", CrewRules.Validate(form, ["Crew 1"]).Errors);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("10", true)]
    [InlineData("0", false)]
    [InlineData("11", false)]
    [InlineData("-2", false)]
    [InlineData("2.5", false)]
    [InlineData("two", false)]
    [InlineData("", false)]
    [InlineData("99999999999", false)]
    public void Size_is_a_whole_number_from_one_to_ten(string size, bool valid)
    {
        var form = Good();
        form.Size = size;

        Assert.Equal(valid, CrewRules.Validate(form, []).IsValid);
    }

    [Theory]
    [InlineData("green", true)]
    [InlineData("purple", true)]
    [InlineData("#ff0000", false)]
    [InlineData("red; background:url(x)", false)]
    [InlineData("", false)]
    public void Only_listed_colors_are_allowed(string color, bool valid)
    {
        var form = Good();
        form.Color = color;

        Assert.Equal(valid, CrewRules.Validate(form, []).IsValid);
    }

    [Fact]
    public void Notes_are_cut_to_the_limit()
    {
        var form = Good();
        form.Notes = new string('n', 500);

        Assert.Equal(CrewRules.MaxNotesLength, CrewRules.Validate(form, []).Update!.Notes!.Length);
    }

    [Fact]
    public void Color_normalizing_falls_back_to_the_default()
    {
        Assert.Equal("blue", CrewColors.Normalize("blue"));
        Assert.Equal(CrewColors.Default, CrewColors.Normalize("nonsense"));
        Assert.Equal(CrewColors.Default, CrewColors.Normalize(null));
    }
}

public class WeekRulesTests
{
    private static readonly DateOnly Monday = new(2026, 12, 21);
    private static readonly IReadOnlySet<int> Employees = new HashSet<int> { 1, 2, 3 };
    private static readonly IReadOnlySet<int> Crews = new HashSet<int> { 10, 11 };

    private static AssignmentValidation Check(params AssignmentEntry[] entries) =>
        WeekRules.Validate(Monday, entries, Employees, Crews);

    [Theory]
    [InlineData(2026, 12, 21, 2026, 12, 21)]   // Monday
    [InlineData(2026, 12, 24, 2026, 12, 21)]   // Thursday
    [InlineData(2026, 12, 27, 2026, 12, 21)]   // Sunday belongs to the week that started the Monday before
    [InlineData(2026, 12, 28, 2026, 12, 28)]
    public void Weeks_start_on_monday(int y, int m, int d, int ey, int em, int ed)
    {
        Assert.Equal(new DateOnly(ey, em, ed), WeekRules.MondayOf(new DateOnly(y, m, d)));
    }

    [Fact]
    public void Good_entries_are_accepted_and_sorted()
    {
        var result = Check(
            new AssignmentEntry(Monday.AddDays(2), 1, 11),
            new AssignmentEntry(Monday, 2, 10),
            new AssignmentEntry(Monday, 1, 10));

        Assert.True(result.IsValid);
        Assert.Equal(
            new[] { new AssignmentEntry(Monday, 1, 10), new AssignmentEntry(Monday, 2, 10), new AssignmentEntry(Monday.AddDays(2), 1, 11) },
            result.Entries!.ToArray());
    }

    [Fact]
    public void An_empty_week_is_fine()
    {
        Assert.True(Check().IsValid);
    }

    [Fact]
    public void A_person_cannot_be_on_two_crews_on_one_day()
    {
        var result = Check(new AssignmentEntry(Monday, 1, 10), new AssignmentEntry(Monday, 1, 11));

        Assert.Contains("An employee can be on only one crew each day.", result.Errors);
    }

    [Fact]
    public void The_same_person_may_work_a_different_crew_on_another_day()
    {
        Assert.True(Check(new AssignmentEntry(Monday, 1, 10), new AssignmentEntry(Monday.AddDays(1), 1, 11)).IsValid);
    }

    [Fact]
    public void Days_outside_the_week_are_refused()
    {
        Assert.False(Check(new AssignmentEntry(Monday.AddDays(-1), 1, 10)).IsValid);
        Assert.False(Check(new AssignmentEntry(Monday.AddDays(7), 1, 10)).IsValid);
        Assert.True(Check(new AssignmentEntry(Monday.AddDays(6), 1, 10)).IsValid);
    }

    [Fact]
    public void Unknown_employees_and_crews_are_refused()
    {
        Assert.False(Check(new AssignmentEntry(Monday, 99, 10)).IsValid);
        Assert.False(Check(new AssignmentEntry(Monday, 1, 99)).IsValid);
    }

    [Fact]
    public void A_week_must_start_on_a_monday()
    {
        var result = WeekRules.Validate(Monday.AddDays(1), [], Employees, Crews);

        Assert.Contains("A week must start on a Monday.", result.Errors);
    }

    [Fact]
    public void An_oversized_save_is_refused_before_anything_else_is_checked()
    {
        var entries = Enumerable.Range(0, WeekRules.MaxEntries + 1).Select(i => new AssignmentEntry(Monday, i, 10)).ToList();

        var result = WeekRules.Validate(Monday, entries, Employees, Crews);

        Assert.False(result.IsValid);
        Assert.Single(result.Errors);
    }
}

public sealed class CrewStorageTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-crew-{Guid.NewGuid():N}.db");

    private sealed class FixedClock : TimeProvider
    {
        // Wednesday 11 November 2026, so the seeded weeks start on Monday 9 November.
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 11, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static readonly DateOnly SeededMonday = new(2026, 11, 9);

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

    private static CrewUpdate NewCrew(string name) => new(name, 2, "red", "test");

    [Fact]
    public async Task Demo_mode_seeds_three_crews_with_colors_and_notes()
    {
        await using var sp = await BuildDemoAsync();

        var crews = await sp.GetRequiredService<ICrewRepository>().GetAllAsync();

        Assert.Equal(new[] { "Crew 1", "Crew 2", "Crew 3" }, crews.Select(c => c.Name).ToArray());
        Assert.Equal(3, crews.Select(c => c.Color).Distinct().Count());
        Assert.All(crews, c => Assert.True(CrewColors.IsValid(c.Color)));
        Assert.All(crews, c => Assert.False(string.IsNullOrWhiteSpace(c.Notes)));
    }

    [Fact]
    public async Task Seeded_assignments_follow_the_rules_for_two_weeks()
    {
        await using var sp = await BuildDemoAsync();
        var crewRepo = sp.GetRequiredService<ICrewRepository>();
        var employees = (await sp.GetRequiredService<IEmployeeRepository>().GetAllAsync()).ToDictionary(e => e.EmployeeId);
        var crews = (await crewRepo.GetAllAsync()).ToDictionary(c => c.Id);

        foreach (var weekStart in new[] { SeededMonday, SeededMonday.AddDays(7) })
        {
            var week = await crewRepo.GetWeekAsync(weekStart);

            Assert.NotEmpty(week);
            Assert.Empty(week.GroupBy(a => (a.Date, a.EmployeeId)).Where(g => g.Count() > 1));   // one crew per person per day
            Assert.All(week, a =>
            {
                var employee = employees[a.EmployeeId];
                Assert.True(employee.Active);
                Assert.Contains(employee.Availability, w => w.Day == a.Date.DayOfWeek);           // only on days they can work
            });
            foreach (var group in week.GroupBy(a => (a.Date, a.CrewId)))
                Assert.True(group.Count() <= crews[group.Key.CrewId].Size);                      // never more than the crew's size
        }

        Assert.Empty(await crewRepo.GetWeekAsync(SeededMonday.AddDays(14)));
    }

    [Fact]
    public async Task Crews_can_be_added_up_to_five_and_no_more()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewRepository>();

        Assert.NotNull(await repo.AddAsync(NewCrew("Crew 4")));
        Assert.NotNull(await repo.AddAsync(NewCrew("Crew 5")));
        Assert.Null(await repo.AddAsync(NewCrew("Crew 6")));

        var crews = await repo.GetAllAsync();
        Assert.Equal(CrewRules.MaxCrews, crews.Count);
        Assert.DoesNotContain(crews, c => c.Name == "Crew 6");
        Assert.Equal("red", crews.Single(c => c.Name == "Crew 5").Color);
    }

    [Fact]
    public async Task A_crew_can_be_renamed_resized_and_recolored()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewRepository>();
        var id = (await repo.GetAllAsync())[1].Id;

        Assert.True(await repo.UpdateAsync(id, new CrewUpdate("Night crew", 4, "purple", null)));

        var changed = (await repo.GetAllAsync()).Single(c => c.Id == id);
        Assert.Equal(new CrewInfo(id, "Night crew", 4, "purple", null), changed);
        Assert.False(await repo.UpdateAsync(99999, NewCrew("Nobody")));
    }

    [Fact]
    public async Task Deleting_a_crew_moves_its_visits_and_clears_its_people_and_assignments()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewRepository>();
        var crews = await repo.GetAllAsync();
        var first = crews[0];
        var second = crews[1];

        var visitsBefore = await CountVisitsAsync(sp);
        var firstBefore = await CountVisitsAsync(sp, first.Id);
        var secondBefore = await CountVisitsAsync(sp, second.Id);
        Assert.True(firstBefore > 0);        // the demo plans every day across several crews
        Assert.True(secondBefore > 0);

        Assert.Equal(CrewDeleteResult.Deleted, await repo.DeleteAsync(first.Id));

        var after = await repo.GetAllAsync();
        Assert.DoesNotContain(after, c => c.Id == first.Id);
        Assert.Equal(visitsBefore, await CountVisitsAsync(sp));                          // nothing lost
        Assert.Equal(firstBefore + secondBefore, await CountVisitsAsync(sp, second.Id)); // moved to the oldest remaining crew
        await AssertStopNumbersAreUniquePerDayAsync(sp, second.Id);
        Assert.DoesNotContain(await repo.GetWeekAsync(SeededMonday), a => a.CrewId == first.Id);
        Assert.DoesNotContain(await sp.GetRequiredService<IEmployeeRepository>().GetAllAsync(), e => e.CrewId == first.Id);
    }

    [Fact]
    public async Task The_last_crew_and_unknown_crews_cannot_be_deleted()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewRepository>();
        var crews = await repo.GetAllAsync();

        Assert.Equal(CrewDeleteResult.NotFound, await repo.DeleteAsync(99999));
        Assert.Equal(CrewDeleteResult.Deleted, await repo.DeleteAsync(crews[0].Id));
        Assert.Equal(CrewDeleteResult.Deleted, await repo.DeleteAsync(crews[1].Id));
        Assert.Equal(CrewDeleteResult.LastCrew, await repo.DeleteAsync(crews[2].Id));
        Assert.Single(await repo.GetAllAsync());
    }

    [Fact]
    public async Task Saving_a_week_replaces_that_week_only()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewRepository>();
        var employeeId = (await sp.GetRequiredService<IEmployeeRepository>().GetAllAsync()).First(e => e.Active).EmployeeId;
        var crewId = (await repo.GetAllAsync())[2].Id;
        var nextWeekBefore = await repo.GetWeekAsync(SeededMonday.AddDays(7));

        var entries = new[] { new AssignmentEntry(SeededMonday.AddDays(3), employeeId, crewId) };
        Assert.True(await repo.SaveWeekAsync(SeededMonday, entries));

        Assert.Equal(entries, (await repo.GetWeekAsync(SeededMonday)).ToArray());
        Assert.Equal(nextWeekBefore.ToArray(), (await repo.GetWeekAsync(SeededMonday.AddDays(7))).ToArray());
    }

    [Fact]
    public async Task A_bad_save_changes_nothing()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewRepository>();
        var before = await repo.GetWeekAsync(SeededMonday);
        var crewId = (await repo.GetAllAsync())[0].Id;

        Assert.False(await repo.SaveWeekAsync(SeededMonday, [new AssignmentEntry(SeededMonday, 99999, crewId)]));
        Assert.False(await repo.SaveWeekAsync(SeededMonday, [new AssignmentEntry(SeededMonday, 1, 99999)]));
        Assert.False(await repo.SaveWeekAsync(SeededMonday, [new AssignmentEntry(SeededMonday.AddDays(9), 1, crewId)]));
        Assert.False(await repo.SaveWeekAsync(SeededMonday.AddDays(1), []));

        Assert.Equal(before.ToArray(), (await repo.GetWeekAsync(SeededMonday)).ToArray());
    }

    [Fact]
    public async Task Only_active_employees_can_be_put_on_a_crew()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewRepository>();
        var inactive = (await sp.GetRequiredService<IEmployeeRepository>().GetAllAsync()).First(e => !e.Active);
        var crewId = (await repo.GetAllAsync())[0].Id;
        var before = await repo.GetWeekAsync(SeededMonday);

        Assert.False(await repo.SaveWeekAsync(SeededMonday, [new AssignmentEntry(SeededMonday, inactive.EmployeeId, crewId)]));

        Assert.Equal(before.ToArray(), (await repo.GetWeekAsync(SeededMonday)).ToArray());
    }

    [Fact]
    public async Task Making_an_employee_inactive_clears_their_crew_days()
    {
        await using var sp = await BuildDemoAsync();
        var crewRepo = sp.GetRequiredService<ICrewRepository>();
        var employeeRepo = sp.GetRequiredService<IEmployeeRepository>();

        var assigned = (await crewRepo.GetWeekAsync(SeededMonday)).Select(a => a.EmployeeId).Distinct().ToList();
        var target = (await employeeRepo.GetAllAsync()).First(e => assigned.Contains(e.EmployeeId));
        var other = assigned.First(id => id != target.EmployeeId);
        var othersBefore = (await crewRepo.GetWeekAsync(SeededMonday)).Count(a => a.EmployeeId == other);

        var update = new EmployeeUpdate(
            target.FirstName, target.LastName, target.JobTitle, target.Phone, target.Email, target.HireDate,
            Active: false, target.Notes, target.CrewId,
            target.Availability.Select(a => new AvailabilityWindow(a.Day, a.Start, a.End)).ToList());
        Assert.True(await employeeRepo.UpdateAsync(target.EmployeeId, update));

        foreach (var weekStart in new[] { SeededMonday, SeededMonday.AddDays(7) })
            Assert.DoesNotContain(await crewRepo.GetWeekAsync(weekStart), a => a.EmployeeId == target.EmployeeId);
        Assert.Equal(othersBefore, (await crewRepo.GetWeekAsync(SeededMonday)).Count(a => a.EmployeeId == other));
    }

    [Fact]
    public async Task An_edit_that_keeps_an_employee_active_keeps_their_crew_days()
    {
        await using var sp = await BuildDemoAsync();
        var crewRepo = sp.GetRequiredService<ICrewRepository>();
        var employeeRepo = sp.GetRequiredService<IEmployeeRepository>();
        var before = await crewRepo.GetWeekAsync(SeededMonday);
        var target = (await employeeRepo.GetAllAsync()).First(e => before.Any(a => a.EmployeeId == e.EmployeeId));

        var update = new EmployeeUpdate(
            target.FirstName, target.LastName, target.JobTitle, target.Phone, target.Email, target.HireDate,
            Active: true, "edited", target.CrewId,
            target.Availability.Select(a => new AvailabilityWindow(a.Day, a.Start, a.End)).ToList());
        Assert.True(await employeeRepo.UpdateAsync(target.EmployeeId, update));

        Assert.Equal(before.ToArray(), (await crewRepo.GetWeekAsync(SeededMonday)).ToArray());
    }

    [Fact]
    public async Task An_empty_save_clears_the_week()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewRepository>();

        Assert.True(await repo.SaveWeekAsync(SeededMonday, []));

        Assert.Empty(await repo.GetWeekAsync(SeededMonday));
        Assert.NotEmpty(await repo.GetWeekAsync(SeededMonday.AddDays(7)));
    }

    // On any one day a crew's stops are numbered 1, 2, 3 ... with no repeats.
    private static async Task AssertStopNumbersAreUniquePerDayAsync(ServiceProvider sp, int crewId)
    {
        await using var db = await sp.GetRequiredService<IDbContextFactory<RoutingDbContext>>().CreateDbContextAsync();
        var visits = await db.Visits.AsNoTracking().Where(v => v.CrewId == crewId).ToListAsync();

        foreach (var day in visits.GroupBy(v => v.Date))
            Assert.Equal(Enumerable.Range(1, day.Count()).ToArray(), day.Select(v => v.Sequence).OrderBy(n => n).ToArray());
    }

    private static async Task<int> CountVisitsAsync(ServiceProvider sp, int? crewId = null)
    {
        await using var db = await sp.GetRequiredService<IDbContextFactory<RoutingDbContext>>().CreateDbContextAsync();
        return await db.Visits.CountAsync(v => crewId == null || v.CrewId == crewId);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _dbFile, _dbFile + "-shm", _dbFile + "-wal" })
            if (File.Exists(f)) File.Delete(f);
    }
}
