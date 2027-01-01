using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public class RainDayRuleTests
{
    [Theory]
    [InlineData(2026, 11, 9, 2026, 11, 10)]  // Monday -> Tuesday
    [InlineData(2026, 11, 14, 2026, 11, 16)] // Saturday -> Monday (Sunday is skipped)
    public void TheNextWorkDaySkipsSunday(int y, int m, int d, int ey, int em, int ed) =>
        Assert.Equal(new DateOnly(ey, em, ed), StopMoveRules.NextWorkDay(new DateOnly(y, m, d)));

    [Fact]
    public void NoNextWorkDayOutsideTheCalendar() =>
        Assert.Null(StopMoveRules.NextWorkDay(new DateOnly(2100, 12, 31)));
}

public sealed class RainDayStorageTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-rain-{Guid.NewGuid():N}.db");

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
    private static readonly DateOnly Saturday = new(2026, 11, 14);

    private static async Task<List<Visit>> WeekAsync(ServiceProvider sp) =>
        (await sp.GetRequiredService<IVisitRepository>().GetForRangeAsync(Monday, Saturday.AddDays(2))).ToList();

    private static async Task<DateOnly> BusyDayAsync(ServiceProvider sp) =>
        (await WeekAsync(sp)).Where(v => v.Date < Saturday).GroupBy(v => v.Date).First(g => g.Count() >= 3).Key;

    [Fact]
    public async Task EveryOpenStopMovesToTheNextDayAfterItsOwnStopsAndNothingIsLost()
    {
        await using var sp = await BuildDemoAsync();
        var moves = sp.GetRequiredService<IStopMoveRepository>();
        var from = await BusyDayAsync(sp);
        var to = from.AddDays(1);
        var before = await WeekAsync(sp);
        var moving = before.Where(v => v.Date == from).ToList();
        var targetBefore = before.Where(v => v.Date == to).ToList();

        var result = await moves.MoveDayAsync(new DayMove(from, to));

        Assert.True(result.Moved, result.Error);
        Assert.Equal(moving.Count, result.Count);
        var after = await WeekAsync(sp);
        Assert.Equal(before.Count, after.Count);                                      // none lost, none duplicated
        Assert.Equal(before.Select(v => v.Id).Order(), after.Select(v => v.Id).Order());
        Assert.DoesNotContain(after, v => v.Date == from);
        Assert.Equal(targetBefore.Count + moving.Count, after.Count(v => v.Date == to));
        foreach (var crewDay in after.Where(v => v.Date == to).GroupBy(v => v.CrewId))
            Assert.Equal(Enumerable.Range(1, crewDay.Count()), crewDay.Select(v => v.Sequence).Order()); // numbered 1..n
        foreach (var stop in moving)
            Assert.Equal(stop.CrewId, after.Single(v => v.Id == stop.Id).CrewId);       // same crew
        foreach (var own in targetBefore)
        {
            var now = after.Single(v => v.Id == own.Id);
            var newcomersBefore = after.Where(v => v.Date == to && v.CrewId == now.CrewId && moving.Any(m => m.Id == v.Id));
            Assert.All(newcomersBefore, n => Assert.True(n.Sequence > now.Sequence));    // added after the day's own stops
        }
    }

    [Fact]
    public async Task CompletedStopsStayAndSkippedOnesKeepTheirReason()
    {
        await using var sp = await BuildDemoAsync();
        var moves = sp.GetRequiredService<IStopMoveRepository>();
        var outcomes = sp.GetRequiredService<IOutcomeRepository>();
        var from = await BusyDayAsync(sp);
        var to = from.AddDays(1);
        var day = (await WeekAsync(sp)).Where(v => v.Date == from).OrderBy(v => v.Id).ToList();
        await outcomes.SetAsync(new OutcomeForm(from, day[0].CustomerId, OutcomeChoice.Completed, null, "30"));
        await outcomes.SetAsync(new OutcomeForm(from, day[1].CustomerId, OutcomeChoice.Skipped, "Rain", null));

        var result = await moves.MoveDayAsync(new DayMove(from, to));

        Assert.True(result.Moved, result.Error);
        Assert.Equal(day.Count - 1, result.Count);
        var after = await WeekAsync(sp);
        Assert.Equal(from, after.Single(v => v.Id == day[0].Id).Date);                  // completed stays
        Assert.Equal(to, after.Single(v => v.Id == day[1].Id).Date);
        var marks = await outcomes.GetRangeAsync(Monday, Saturday.AddDays(2));
        Assert.Equal(OutcomeStatus.Completed, marks[from][day[0].CustomerId].Status);
        Assert.Equal(new StopOutcome(OutcomeStatus.Rescheduled, "Rain", null), marks[to][day[1].CustomerId]);
        Assert.False(marks[from].ContainsKey(day[1].CustomerId));
    }

    [Fact]
    public async Task RefusedMovesChangeNothing()
    {
        await using var sp = await BuildDemoAsync();
        var moves = sp.GetRequiredService<IStopMoveRepository>();
        var outcomes = sp.GetRequiredService<IOutcomeRepository>();
        var from = await BusyDayAsync(sp);
        var before = (await WeekAsync(sp)).Select(v => (v.Id, v.Date, v.CrewId, v.Sequence)).Order().ToList();

        Assert.False((await moves.MoveDayAsync(new DayMove(from, from))).Moved);                          // same day
        Assert.False((await moves.MoveDayAsync(new DayMove(from, new DateOnly(2026, 11, 15)))).Moved);    // a Sunday
        Assert.False((await moves.MoveDayAsync(new DayMove(from, new DateOnly(1990, 1, 1)))).Moved);      // outside the calendar
        Assert.False((await moves.MoveDayAsync(new DayMove(new DateOnly(2026, 11, 15), from))).Moved);    // nothing on a Sunday

        foreach (var visit in (await WeekAsync(sp)).Where(v => v.Date == from))
            await outcomes.SetAsync(new OutcomeForm(from, visit.CustomerId, OutcomeChoice.Completed, null, null));
        Assert.False((await moves.MoveDayAsync(new DayMove(from, from.AddDays(1)))).Moved);              // all completed: nothing open

        var after = (await WeekAsync(sp)).Select(v => (v.Id, v.Date, v.CrewId, v.Sequence)).Order().ToList();
        Assert.Equal(before, after);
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
