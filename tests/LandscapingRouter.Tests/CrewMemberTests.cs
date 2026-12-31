using LandscapingRouter.Application;
using LandscapingRouter.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public sealed class CrewMemberTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-members-{Guid.NewGuid():N}.db");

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

    private static readonly DateOnly Monday = new(2026, 11, 9);
    private static readonly DateOnly Tuesday = new(2026, 11, 10);

    private static async Task<IReadOnlyList<AssignmentEntry>> WeekAsync(ServiceProvider sp) =>
        await sp.GetRequiredService<ICrewRepository>().GetWeekAsync(Monday);

    [Fact]
    public async Task AddingSomeoneShowsThemInTheWeeklyGridForThatDayOnly()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewMemberRepository>();
        var employees = await sp.GetRequiredService<IEmployeeRepository>().GetAllAsync();
        var crews = await sp.GetRequiredService<ICrewRepository>().GetAllAsync();
        var before = await WeekAsync(sp);
        var free = employees.First(e => e.Active && !before.Any(a => a.Date == Tuesday && a.EmployeeId == e.EmployeeId));

        Assert.True(await repo.SetMemberAsync(Tuesday, free.EmployeeId, crews[0].Id));

        var after = await WeekAsync(sp);
        Assert.Contains(new AssignmentEntry(Tuesday, free.EmployeeId, crews[0].Id), after);
        Assert.Equal(before.Count + 1, after.Count);
        Assert.Equal(before.Where(a => a.Date != Tuesday), after.Where(a => a.Date != Tuesday)); // other days untouched
    }

    [Fact]
    public async Task AddingSomeoneAlreadyOnAnotherCrewMovesThemSoTheyAreOnOneCrewThatDay()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewMemberRepository>();
        var crews = await sp.GetRequiredService<ICrewRepository>().GetAllAsync();
        var before = await WeekAsync(sp);
        var onCrew = before.First(a => a.Date == Monday);
        var target = crews.First(c => c.Id != onCrew.CrewId);

        Assert.True(await repo.SetMemberAsync(Monday, onCrew.EmployeeId, target.Id));

        var after = await WeekAsync(sp);
        var rows = after.Where(a => a.Date == Monday && a.EmployeeId == onCrew.EmployeeId).ToList();
        Assert.Equal(target.Id, Assert.Single(rows).CrewId);
        Assert.Equal(before.Count, after.Count);
    }

    [Fact]
    public async Task RemovingTakesThemOffTheDayAndRemovingAgainIsHarmless()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewMemberRepository>();
        var before = await WeekAsync(sp);
        var onCrew = before.First(a => a.Date == Monday);

        Assert.True(await repo.SetMemberAsync(Monday, onCrew.EmployeeId, null));
        Assert.True(await repo.SetMemberAsync(Monday, onCrew.EmployeeId, null));

        var after = await WeekAsync(sp);
        Assert.DoesNotContain(after, a => a.Date == Monday && a.EmployeeId == onCrew.EmployeeId);
        Assert.Equal(before.Count - 1, after.Count);
    }

    [Fact]
    public async Task InactiveEmployeesMissingCrewsAndMadeUpIdsAreRefusedAndNothingChanges()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewMemberRepository>();
        var employees = await sp.GetRequiredService<IEmployeeRepository>().GetAllAsync();
        var crews = await sp.GetRequiredService<ICrewRepository>().GetAllAsync();
        var inactive = employees.First(e => !e.Active);
        var active = employees.First(e => e.Active);
        var before = await WeekAsync(sp);

        Assert.False(await repo.SetMemberAsync(Tuesday, inactive.EmployeeId, crews[0].Id)); // only active employees
        Assert.False(await repo.SetMemberAsync(Tuesday, active.EmployeeId, 9999));          // no such crew
        Assert.False(await repo.SetMemberAsync(Tuesday, 999999, crews[0].Id));              // no such person
        Assert.False(await repo.SetMemberAsync(Tuesday, 999999, null));                     // no such person to remove
        Assert.False(await repo.SetMemberAsync(new DateOnly(1980, 1, 1), active.EmployeeId, crews[0].Id)); // outside the calendar

        Assert.Equal(before, await WeekAsync(sp));
    }

    [Fact]
    public async Task ACrewCanGoOverItsSizeSoThePageCanFlagIt()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICrewMemberRepository>();
        var employees = await sp.GetRequiredService<IEmployeeRepository>().GetAllAsync();
        var crew = (await sp.GetRequiredService<ICrewRepository>().GetAllAsync()).OrderBy(c => c.Size).First();

        foreach (var person in employees.Where(e => e.Active).Take(crew.Size + 1))
            Assert.True(await repo.SetMemberAsync(Tuesday, person.EmployeeId, crew.Id));

        var count = (await WeekAsync(sp)).Count(a => a.Date == Tuesday && a.CrewId == crew.Id);
        Assert.True(count > crew.Size);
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
