using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public class ProposalEngineTests
{
    private static readonly GeoPoint Depot = new(0, 0);
    private static readonly DateOnly Monday = new(2026, 11, 9);

    private static Customer House(int id, double degrees, DayOfWeek day, int minutes = 60,
        VisitFrequency frequency = VisitFrequency.Monthly) => new()
    {
        Id = id,
        Name = $"C{id}",
        Address = "x",
        Latitude = 0.1 * Math.Sin(degrees * Math.PI / 180),
        Longitude = 0.1 * Math.Cos(degrees * Math.PI / 180),
        PreferredDay = day,
        Frequency = frequency,
        ServiceMinutes = minutes,
        IsActive = true
    };

    private static readonly CrewInfo[] Crews =
    [
        new(1, "Crew 1", 2, "green", null),
        new(2, "Crew 2", 2, "blue", null),
        new(3, "Crew 3", 2, "orange", null)
    ];

    private static Employee Person(int id, DayOfWeek[] days, int? crewId = null, bool active = true) => new()
    {
        EmployeeId = id,
        FirstName = $"P{id}",
        LastName = "X",
        Active = active,
        CrewId = crewId,
        Availability = days.Select(d => new EmployeeAvailability { EmployeeId = id, Day = d }).ToList()
    };

    private static ProposalEngine Engine() => new(new NearestNeighborRouteSolver());

    private static IReadOnlyList<DayProposal> Propose(
        IReadOnlyList<DateOnly> days, IReadOnlyList<Customer> customers,
        IReadOnlyList<Employee>? employees = null, IReadOnlyList<KeptStop>? kept = null, IReadOnlySet<DateOnly>? staffed = null) =>
        Engine().Propose(days, customers, Crews, employees ?? [], Depot, kept ?? [], staffed ?? new HashSet<DateOnly>());

    // Monthly customers are due in the second week of the month, on their preferred day. 2026-11-09 is in the second week.
    private static List<Customer> NineMonthlyOnTuesday() =>
        Enumerable.Range(1, 9).Select(i => House(i, i * 40, DayOfWeek.Tuesday)).ToList();

    private static readonly DateOnly Tuesday = Monday.AddDays(1);

    [Fact]
    public void EveryCustomerDueAppearsExactlyOnce()
    {
        var customers = NineMonthlyOnTuesday();
        customers.Add(House(20, 10, DayOfWeek.Monday));
        customers.Add(House(21, 10, DayOfWeek.Wednesday, frequency: VisitFrequency.TwiceMonthly)); // weeks 1 and 3: not due in week 2
        var week = Enumerable.Range(0, 6).Select(n => Monday.AddDays(n)).ToList();

        var proposal = Propose(week, customers);

        var ids = proposal.SelectMany(d => d.Visits).Select(v => v.CustomerId).OrderBy(i => i).ToArray();
        Assert.Equal(Enumerable.Range(1, 9).Append(20).ToArray(), ids);
    }

    [Fact]
    public void AMonthlyCustomerIsNotScheduledTwiceInAMonth()
    {
        var customers = new List<Customer> { House(1, 10, DayOfWeek.Tuesday) };
        var mondays = Enumerable.Range(0, 5).Select(n => new DateOnly(2026, 11, 2).AddDays(7 * n)).ToList(); // all of November

        var visits = mondays.SelectMany(m =>
            Propose(Enumerable.Range(0, 6).Select(n => m.AddDays(n)).ToList(), customers).SelectMany(d => d.Visits)).ToList();

        Assert.Single(visits);
    }

    [Fact]
    public void CrewsGetNearbyHousesAndAboutTheSameHours()
    {
        var proposal = Propose([Tuesday], NineMonthlyOnTuesday()).Single();

        var perCrew = proposal.Visits.GroupBy(v => v.CrewId).ToList();
        Assert.Equal(3, perCrew.Count);
        Assert.All(perCrew, g => Assert.Equal(3, g.Count())); // equal minutes, so three houses each
        Assert.All(perCrew, g => Assert.Equal(Enumerable.Range(1, 3).ToArray(), g.Select(v => v.Sequence).OrderBy(n => n).ToArray()));
    }

    [Fact]
    public void TheSameInputGivesTheSameProposal()
    {
        var customers = NineMonthlyOnTuesday();
        var employees = Enumerable.Range(1, 8).Select(i => Person(i, [DayOfWeek.Tuesday])).ToList();

        var first = Propose([Tuesday], customers, employees);
        var second = Propose([Tuesday], customers, employees);

        Assert.Equal(first.Single().Visits, second.Single().Visits);
        Assert.Equal(first.Single().Members, second.Single().Members);
    }

    [Fact]
    public void StopsKeptByHandStayOnTheirCrewAndDayAndAreNotProposedAgain()
    {
        var customers = NineMonthlyOnTuesday();
        // Customer 5 was put on crew 2, first place, by hand. Customer 9 was moved by hand to Wednesday.
        var kept = new List<KeptStop>
        {
            new(Tuesday, 5, 2, 1),
            new(Tuesday.AddDays(1), 9, 3, 1)
        };

        var days = Propose([Tuesday], customers, kept: kept);

        var tuesday = days.Single(d => d.Date == Tuesday);
        var five = tuesday.Visits.Single(v => v.CustomerId == 5);
        Assert.Equal(2, five.CrewId);
        Assert.Equal(1, five.Sequence);
        Assert.DoesNotContain(tuesday.Visits, v => v.CustomerId == 9); // 9 is kept on Wednesday, so not proposed again
        Assert.Equal(8, tuesday.Visits.Count);
        Assert.All(tuesday.Visits.GroupBy(v => v.CrewId), g =>
            Assert.Equal(Enumerable.Range(1, g.Count()).ToArray(), g.Select(v => v.Sequence).OrderBy(n => n).ToArray()));
    }

    [Fact]
    public void InactiveCustomersAreNotProposed()
    {
        var customers = NineMonthlyOnTuesday();
        customers[0].IsActive = false;

        var proposal = Propose([Tuesday], customers).Single();

        Assert.DoesNotContain(proposal.Visits, v => v.CustomerId == customers[0].Id);
        Assert.Equal(8, proposal.Visits.Count);
    }

    [Fact]
    public void ADayWithNothingDueIsEmptyAndHasNoCrewProposal()
    {
        var proposal = Propose([Monday.AddDays(2)], NineMonthlyOnTuesday()).Single();

        Assert.Empty(proposal.Visits);
        Assert.Null(proposal.Members);
    }

    [Fact]
    public void ADayThatAlreadyHasPeopleKeepsThem()
    {
        var employees = new[] { Person(1, [DayOfWeek.Tuesday]) };

        var proposal = Propose([Tuesday], NineMonthlyOnTuesday(), employees, staffed: new HashSet<DateOnly> { Tuesday }).Single();

        Assert.Null(proposal.Members);
    }

    [Fact]
    public void LongDaysAreFlaggedOverNineHoursOnSite()
    {
        Assert.False(ProposalRules.IsLongDay(540));
        Assert.True(ProposalRules.IsLongDay(541));
    }

    // --- crew staffing ---

    [Fact]
    public void StaffingUsesOnlyActiveAvailablePeopleOnceEachAndNeverMoreThanASize()
    {
        var employees = new[]
        {
            Person(1, [DayOfWeek.Tuesday], crewId: 1),
            Person(2, [DayOfWeek.Tuesday], crewId: 1),
            Person(3, [DayOfWeek.Tuesday], crewId: 1),            // crew 1 has room for two, so this one goes elsewhere
            Person(4, [DayOfWeek.Tuesday], active: false),          // inactive
            Person(5, [DayOfWeek.Monday]),                          // not available on Tuesday
            Person(6, [DayOfWeek.Tuesday])
        };

        var staff = CrewStaffing.Propose(Tuesday, Crews, employees);

        Assert.Equal(new[] { 1, 2, 3, 6 }, staff.Select(m => m.EmployeeId).OrderBy(i => i).ToArray());
        Assert.Equal(staff.Count, staff.Select(m => m.EmployeeId).Distinct().Count());
        Assert.All(staff.GroupBy(m => m.CrewId), g => Assert.True(g.Count() <= 2));
        Assert.Equal(new[] { 1, 2 }, staff.Where(m => m.CrewId == 1).Select(m => m.EmployeeId).OrderBy(i => i).ToArray());
    }

    [Fact]
    public void StaffingStopsWhenEveryCrewIsFull()
    {
        var employees = Enumerable.Range(1, 20).Select(i => Person(i, [DayOfWeek.Tuesday])).ToList();

        var staff = CrewStaffing.Propose(Tuesday, Crews, employees);

        Assert.Equal(6, staff.Count); // three crews of two
    }

    // --- rules ---

    [Fact]
    public void ValidateAcceptsAGoodProposalAndRefusesBadOnes()
    {
        var good = new[] { new DayProposal(Tuesday, [new ProposedVisit(1, 1, 1), new ProposedVisit(2, 1, 2)], [new ProposedMember(7, 1)]) };
        var customers = new HashSet<int> { 1, 2 };
        var crews = new HashSet<int> { 1, 2, 3 };
        var people = new HashSet<int> { 7 };

        Assert.Empty(ProposalRules.Validate(good, customers, crews, people));

        DayProposal Day(IReadOnlyList<ProposedVisit> visits, IReadOnlyList<ProposedMember>? members = null, DateOnly? date = null) =>
            new(date ?? Tuesday, visits, members);

        Assert.NotEmpty(ProposalRules.Validate([Day([new ProposedVisit(99, 1, 1)])], customers, crews, people));            // no such customer
        Assert.NotEmpty(ProposalRules.Validate([Day([new ProposedVisit(1, 9, 1)])], customers, crews, people));             // no such crew
        Assert.NotEmpty(ProposalRules.Validate([Day([new ProposedVisit(1, 1, 1), new ProposedVisit(1, 2, 1)])], customers, crews, people)); // twice
        Assert.NotEmpty(ProposalRules.Validate([Day([new ProposedVisit(1, 1, 2)])], customers, crews, people));             // numbering starts at 2
        Assert.NotEmpty(ProposalRules.Validate([Day([], [new ProposedMember(8, 1)])], customers, crews, people));           // not an active employee
        Assert.NotEmpty(ProposalRules.Validate([Day([], [new ProposedMember(7, 1), new ProposedMember(7, 2)])], customers, crews, people)); // two crews
        Assert.NotEmpty(ProposalRules.Validate([Day([], date: new DateOnly(2026, 11, 15))], customers, crews, people));     // Sunday
        Assert.NotEmpty(ProposalRules.Validate([Day([]), Day([])], customers, crews, people));                              // same day twice
        Assert.NotEmpty(ProposalRules.Validate([Day([], date: Tuesday), Day([], date: Tuesday.AddDays(7))], customers, crews, people)); // two weeks
        Assert.NotEmpty(ProposalRules.Validate([], customers, crews, people));
    }
}

public sealed class ProposalStorageTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-propose-{Guid.NewGuid():N}.db");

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

    private static readonly GeoPoint Depot = new(34.0232, -84.3616);

    // The demo plans four weeks from 2026-11-09, so this Monday is empty.
    private static readonly DateOnly EmptyMonday = new(2026, 12, 7);
    private static readonly DateOnly Saturday = EmptyMonday.AddDays(5);

    // The days of the empty week on which someone is due, worked out from the customers so the tests do not guess.
    private static async Task<List<DateOnly>> DueDaysAsync(ServiceProvider sp)
    {
        var customers = await sp.GetRequiredService<ICustomerRepository>().GetActiveAsync();
        return Enumerable.Range(0, 6).Select(n => EmptyMonday.AddDays(n))
            .Where(day => customers.Any(c => WeekPlanner.IsDue(c, day)))
            .ToList();
    }

    private static async Task<List<Visit>> WeekAsync(ServiceProvider sp, DateOnly monday) =>
        (await sp.GetRequiredService<IVisitRepository>().GetForRangeAsync(monday, monday.AddDays(5))).ToList();

    [Fact]
    public async Task ProposeWeekFillsAnEmptyWeekWithEveryDueCustomerOnce()
    {
        await using var sp = await BuildDemoAsync();
        var service = sp.GetRequiredService<ProposalService>();

        var result = await service.ProposeAsync(new ProposalRequest(EmptyMonday, null, ProposalMode.FillEmptyDays), Depot);

        Assert.True(result.Success, result.Message);
        var visits = await WeekAsync(sp, EmptyMonday);
        var customers = await sp.GetRequiredService<ICustomerRepository>().GetActiveAsync();
        var expected = Enumerable.Range(0, 6).Select(n => EmptyMonday.AddDays(n))
            .SelectMany(day => customers.Where(c => WeekPlanner.IsDue(c, day)).Select(c => (day, c.Id)))
            .OrderBy(t => t).ToList();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, visits.Select(v => (v.Date, v.CustomerId)).OrderBy(t => t).ToList());
        Assert.All(visits.GroupBy(v => (v.Date, v.CrewId)), g =>
            Assert.Equal(Enumerable.Range(1, g.Count()).ToArray(), g.Select(v => v.Sequence).OrderBy(n => n).ToArray()));
    }

    [Fact]
    public async Task ProposingStaffsTheCrewsWithActiveAvailablePeopleOncePerDay()
    {
        await using var sp = await BuildDemoAsync();
        await sp.GetRequiredService<ProposalService>()
            .ProposeAsync(new ProposalRequest(EmptyMonday, null, ProposalMode.FillEmptyDays), Depot);

        var assignments = await sp.GetRequiredService<ICrewRepository>().GetWeekAsync(EmptyMonday);
        var employees = (await sp.GetRequiredService<IEmployeeRepository>().GetAllAsync()).ToDictionary(e => e.EmployeeId);
        var crews = (await sp.GetRequiredService<ICrewRepository>().GetAllAsync()).ToDictionary(c => c.Id);

        Assert.NotEmpty(assignments);
        Assert.All(assignments, a =>
        {
            Assert.True(employees[a.EmployeeId].Active);
            Assert.Contains(employees[a.EmployeeId].Availability, w => w.Day == a.Date.DayOfWeek);
        });
        Assert.Empty(assignments.GroupBy(a => (a.Date, a.EmployeeId)).Where(g => g.Count() > 1));
        Assert.All(assignments.GroupBy(a => (a.Date, a.CrewId)), g => Assert.True(g.Count() <= crews[g.Key.CrewId].Size));
    }

    [Fact]
    public async Task ProposeThisDayFillsOnlyThatDayAndAgainChangesNothing()
    {
        await using var sp = await BuildDemoAsync();
        var service = sp.GetRequiredService<ProposalService>();
        var thursday = (await DueDaysAsync(sp)).First();

        var first = await service.ProposeAsync(new ProposalRequest(EmptyMonday, thursday, ProposalMode.FillEmptyDays), Depot);
        var before = await WeekAsync(sp, EmptyMonday);
        var second = await service.ProposeAsync(new ProposalRequest(EmptyMonday, thursday, ProposalMode.FillEmptyDays), Depot);
        var after = await WeekAsync(sp, EmptyMonday);

        Assert.True(first.Success, first.Message);
        Assert.NotEmpty(before);
        Assert.All(before, v => Assert.Equal(thursday, v.Date));
        Assert.False(second.Success); // already planned: left as it is
        Assert.Equal(before.Select(v => (v.Id, v.CrewId, v.Sequence)), after.Select(v => (v.Id, v.CrewId, v.Sequence)));
    }

    [Fact]
    public async Task ProposeWeekLeavesPlannedDaysAloneAndFillsTheRest()
    {
        await using var sp = await BuildDemoAsync();
        var service = sp.GetRequiredService<ProposalService>();
        var dueDays = await DueDaysAsync(sp);
        var thursday = dueDays.First();
        await service.ProposeAsync(new ProposalRequest(EmptyMonday, thursday, ProposalMode.FillEmptyDays), Depot);
        var thursdayBefore = (await WeekAsync(sp, EmptyMonday)).Select(v => (v.Id, v.CrewId, v.Sequence)).ToList();

        var result = await service.ProposeAsync(new ProposalRequest(EmptyMonday, null, ProposalMode.FillEmptyDays), Depot);

        Assert.True(result.Success, result.Message);
        var week = await WeekAsync(sp, EmptyMonday);
        Assert.Equal(thursdayBefore, week.Where(v => v.Date == thursday).Select(v => (v.Id, v.CrewId, v.Sequence)).ToList());
        if (dueDays.Count > 1)
            Assert.Contains(week, v => v.Date != thursday);
        Assert.Equal(week.Select(v => v.CustomerId).Distinct().Count(), week.Count); // nobody twice
    }

    [Fact]
    public async Task ReProposingTwiceGivesTheSameResult()
    {
        await using var sp = await BuildDemoAsync();
        var service = sp.GetRequiredService<ProposalService>();
        await service.ProposeAsync(new ProposalRequest(EmptyMonday, null, ProposalMode.FillEmptyDays), Depot);

        await service.ProposeAsync(new ProposalRequest(EmptyMonday, null, ProposalMode.KeepMyChanges), Depot);
        var first = (await WeekAsync(sp, EmptyMonday)).Select(v => (v.Date, v.CustomerId, v.CrewId, v.Sequence)).ToList();
        await service.ProposeAsync(new ProposalRequest(EmptyMonday, null, ProposalMode.KeepMyChanges), Depot);
        var second = (await WeekAsync(sp, EmptyMonday)).Select(v => (v.Date, v.CustomerId, v.CrewId, v.Sequence)).ToList();

        Assert.NotEmpty(first);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task ReProposingKeepsAStopMovedByHandWhereItWasPut()
    {
        await using var sp = await BuildDemoAsync();
        var service = sp.GetRequiredService<ProposalService>();
        await service.ProposeAsync(new ProposalRequest(EmptyMonday, null, ProposalMode.FillEmptyDays), Depot);
        var week = await WeekAsync(sp, EmptyMonday);
        var crews = await sp.GetRequiredService<ICrewRepository>().GetAllAsync();
        var moved = week.First();
        var otherCrew = crews.First(c => c.Id != moved.CrewId).Id;
        var otherDay = Saturday; // the demo plans nothing on Saturday
        Assert.True(await sp.GetRequiredService<IStopMoveRepository>().MoveAsync(new StopMove(moved.Id, otherDay, otherCrew)));

        var result = await service.ProposeAsync(new ProposalRequest(EmptyMonday, null, ProposalMode.KeepMyChanges), Depot);

        Assert.True(result.Success, result.Message);
        var after = await WeekAsync(sp, EmptyMonday);
        var kept = Assert.Single(after, v => v.CustomerId == moved.CustomerId);
        Assert.Equal(otherDay, kept.Date);
        Assert.Equal(otherCrew, kept.CrewId);
        Assert.Equal(after.Select(v => v.CustomerId).Distinct().Count(), after.Count); // and nobody is planned twice
    }

    [Fact]
    public async Task ConfirmedDaysAreNotChangedByReProposing()
    {
        await using var sp = await BuildDemoAsync();
        var service = sp.GetRequiredService<ProposalService>();
        await service.ProposeAsync(new ProposalRequest(EmptyMonday, null, ProposalMode.FillEmptyDays), Depot);
        var planned = (await WeekAsync(sp, EmptyMonday)).Select(v => v.Date).Distinct().OrderBy(d => d).ToList();
        var confirmedDay = planned[0];
        Assert.True(await sp.GetRequiredService<IPlanStatusRepository>().SetConfirmedAsync(new[] { confirmedDay }, true));
        var before = (await WeekAsync(sp, EmptyMonday)).Where(v => v.Date == confirmedDay).Select(v => (v.Id, v.CrewId, v.Sequence)).ToList();

        var onlyConfirmed = await service.ProposeAsync(new ProposalRequest(EmptyMonday, confirmedDay, ProposalMode.KeepMyChanges), Depot);
        await service.ProposeAsync(new ProposalRequest(EmptyMonday, null, ProposalMode.KeepMyChanges), Depot);

        Assert.False(onlyConfirmed.Success);
        var after = (await WeekAsync(sp, EmptyMonday)).Where(v => v.Date == confirmedDay).Select(v => (v.Id, v.CrewId, v.Sequence)).ToList();
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task BadRequestsAreRefused()
    {
        await using var sp = await BuildDemoAsync();
        var service = sp.GetRequiredService<ProposalService>();

        Assert.False((await service.ProposeAsync(new ProposalRequest(EmptyMonday.AddDays(1), null, ProposalMode.FillEmptyDays), Depot)).Success); // not a Monday
        Assert.False((await service.ProposeAsync(new ProposalRequest(EmptyMonday, EmptyMonday.AddDays(8), ProposalMode.FillEmptyDays), Depot)).Success); // not in the week
        Assert.False((await service.ProposeAsync(new ProposalRequest(new DateOnly(1990, 1, 1), null, ProposalMode.FillEmptyDays), Depot)).Success);
        Assert.Empty(await WeekAsync(sp, EmptyMonday));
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
