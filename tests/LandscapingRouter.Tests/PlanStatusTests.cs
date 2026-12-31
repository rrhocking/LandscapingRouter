using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public class PlanStatusRuleTests
{
    [Theory]
    [InlineData(0, 0, null)]
    [InlineData(4, 0, PlanStatus.Draft)]
    [InlineData(4, 2, PlanStatus.PartlyConfirmed)]
    [InlineData(4, 4, PlanStatus.Confirmed)]
    [InlineData(1, 1, PlanStatus.Confirmed)]
    public void WeekStatus_FollowsHowManyPlannedDaysAreConfirmed(int planned, int confirmed, PlanStatus? expected) =>
        Assert.Equal(expected, PlanStatuses.For(planned, confirmed));

    [Fact]
    public void Labels_SayWhatIsConfirmed()
    {
        Assert.Equal("Draft", PlanStatuses.Label(PlanStatus.Draft));
        Assert.Equal("Confirmed", PlanStatuses.Label(PlanStatus.Confirmed));
        Assert.Equal("Partly confirmed (2 of 4 days)", PlanStatuses.Label(PlanStatus.PartlyConfirmed, 4, 2));
    }

    [Fact]
    public void Dates_MustBeFewDistinctAndCovered()
    {
        var monday = new DateOnly(2026, 12, 28);
        Assert.True(PlanStatuses.AreValidDates(new[] { monday }));
        Assert.False(PlanStatuses.AreValidDates(Array.Empty<DateOnly>()));
        Assert.False(PlanStatuses.AreValidDates(new[] { monday, monday }));
        Assert.False(PlanStatuses.AreValidDates(Enumerable.Range(0, 8).Select(n => monday.AddDays(n)).ToArray()));
        Assert.False(PlanStatuses.AreValidDates(new[] { new DateOnly(1999, 12, 31) }));
    }

    [Fact]
    public void Calendar_ConfirmingOneDayChangesThatDayNotItsNeighbour()
    {
        var month = new DateOnly(2026, 12, 1);
        var tuesday = new DateOnly(2026, 12, 29);
        var wednesday = new DateOnly(2026, 12, 30);
        var houses = new Dictionary<DateOnly, int> { [tuesday] = 5, [wednesday] = 4 };

        var calendar = MonthCalendar.Build(month, houses, new HashSet<DateOnly> { tuesday });

        var week = calendar.Weeks.Single(w => w.Monday == new DateOnly(2026, 12, 28));
        Assert.Equal(PlanStatus.Confirmed, week.Days.Single(d => d.Date == tuesday).Status);
        Assert.Equal(PlanStatus.Draft, week.Days.Single(d => d.Date == wednesday).Status);
        Assert.Null(week.Days.Single(d => d.Date == new DateOnly(2026, 12, 28)).Status); // nothing planned, no chip
        Assert.Equal(PlanStatus.PartlyConfirmed, week.Status);
        Assert.Equal(2, week.PlannedDays);
        Assert.Equal(1, week.ConfirmedDays);
    }

    [Fact]
    public void Calendar_WithNoConfirmedSetEverythingIsDraft()
    {
        var day = new DateOnly(2026, 12, 29);
        var calendar = MonthCalendar.Build(new DateOnly(2026, 12, 1), new Dictionary<DateOnly, int> { [day] = 3 });

        Assert.Equal(PlanStatus.Draft, calendar.Weeks.SelectMany(w => w.Days).Single(d => d.Date == day).Status);
    }
}

public sealed class PlanStatusStorageTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-status-{Guid.NewGuid():N}.db");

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

    private static readonly DateOnly Monday = new(2026, 11, 9);   // the seeded Monday
    private static readonly DateOnly Saturday = new(2026, 11, 14); // the demo never plans Saturday

    // The days of the seeded week that really have houses, read from the database so the tests do not guess.
    private static async Task<DateOnly[]> PlannedDaysAsync(ServiceProvider sp) =>
        (await sp.GetRequiredService<IVisitRepository>().GetForRangeAsync(Monday, Saturday))
            .Select(v => v.Date).Distinct().OrderBy(d => d).ToArray();

    [Fact]
    public async Task EveryDayStartsAsDraft()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IPlanStatusRepository>();

        Assert.Empty(await repo.GetConfirmedAsync(Monday, Monday.AddDays(40)));
    }

    [Fact]
    public async Task ConfirmingOneDayLeavesTheOthersAsDraftAndItCanBeReopened()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IPlanStatusRepository>();
        var planned = await PlannedDaysAsync(sp);
        Assert.True(planned.Length >= 2);
        var one = planned[1];

        Assert.True(await repo.SetConfirmedAsync(new[] { one }, true));
        Assert.True(await repo.SetConfirmedAsync(new[] { one }, true)); // again: still fine, still one row

        var confirmed = await repo.GetConfirmedAsync(Monday, Saturday);
        Assert.Equal(new[] { one }, confirmed.ToArray());

        Assert.True(await repo.SetConfirmedAsync(new[] { one }, false));
        Assert.Empty(await repo.GetConfirmedAsync(Monday, Saturday));
    }

    [Fact]
    public async Task ConfirmingTheWholePlannedWeekWorksAndAnEmptyDayIsRefusedWithoutChangingAnything()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IPlanStatusRepository>();

        var planned = await PlannedDaysAsync(sp);
        Assert.NotEmpty(planned);

        Assert.False(await repo.SetConfirmedAsync(new[] { planned[0], Saturday }, true)); // Saturday has no houses
        Assert.Empty(await repo.GetConfirmedAsync(Monday, Saturday));                      // all or nothing

        Assert.True(await repo.SetConfirmedAsync(planned, true));
        Assert.Equal(planned.Length, (await repo.GetConfirmedAsync(Monday, Saturday)).Count);
    }

    [Fact]
    public async Task InvalidDateListsAreRefused()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IPlanStatusRepository>();

        Assert.False(await repo.SetConfirmedAsync(Array.Empty<DateOnly>(), true));
        Assert.False(await repo.SetConfirmedAsync(new[] { Monday, Monday }, true));
        Assert.False(await repo.SetConfirmedAsync(new[] { new DateOnly(1990, 1, 1) }, false));
    }

    [Fact]
    public async Task TheDemoMarksOneStopAsPlacedByHand()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IPlanStatusRepository>();
        var visits = await sp.GetRequiredService<IVisitRepository>().GetForRangeAsync(Monday, Monday.AddDays(27));

        var placed = await repo.GetHandPlacedAsync(Monday, Monday.AddDays(27));

        var (date, ids) = Assert.Single(placed);
        Assert.Single(ids);
        Assert.Contains(visits, v => v.Date == date && v.CustomerId == ids.Single()); // it is a real stop that day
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
