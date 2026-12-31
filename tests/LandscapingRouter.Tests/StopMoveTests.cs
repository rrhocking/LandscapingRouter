using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public class StopMoveRuleTests
{
    [Fact]
    public void OnlyMondayToSaturdayInTheCalendarYearsAreValidDays()
    {
        Assert.True(StopMoveRules.IsValidDay(new DateOnly(2026, 11, 9)));   // Monday
        Assert.True(StopMoveRules.IsValidDay(new DateOnly(2026, 11, 14)));  // Saturday
        Assert.False(StopMoveRules.IsValidDay(new DateOnly(2026, 11, 15))); // Sunday
        Assert.False(StopMoveRules.IsValidDay(new DateOnly(1999, 12, 30)));
        Assert.False(StopMoveRules.IsValidDay(new DateOnly(2101, 6, 1)));
    }

    [Fact]
    public void OnlyUpAndDownAreValidDirections()
    {
        Assert.True(StopMoveRules.IsValidDirection(-1));
        Assert.True(StopMoveRules.IsValidDirection(1));
        Assert.False(StopMoveRules.IsValidDirection(0));
        Assert.False(StopMoveRules.IsValidDirection(2));
    }

    [Fact]
    public void VisitEdits_RemoveDropsOnlyThatCustomersChangeOnThatDay()
    {
        var edits = new VisitEdits();
        var day = new DateOnly(2026, 11, 9);
        var customer = new Customer { Id = 7, Name = "A", Address = "x" };
        edits.SetNotes(day, customer, "gate");
        edits.SetNotes(day.AddDays(1), customer, "other day");

        edits.Remove(day, 7);

        Assert.False(edits.HasNotesEdit(day, 7));
        Assert.True(edits.HasNotesEdit(day.AddDays(1), 7));
    }
}

public sealed class StopMoveStorageTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-move-{Guid.NewGuid():N}.db");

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
    private static readonly DateOnly Saturday = new(2026, 11, 14); // the demo plans no houses on Saturday
    private static readonly DateOnly Sunday = new(2026, 11, 15);

    private static async Task<List<Visit>> WeekAsync(ServiceProvider sp) =>
        (await sp.GetRequiredService<IVisitRepository>().GetForRangeAsync(Monday, Saturday)).ToList();

    // The numbers 1..n with no gaps and no repeats, for every crew-day in the list.
    private static void AssertNumbered(IEnumerable<Visit> visits) =>
        Assert.All(visits.GroupBy(v => (v.Date, v.CrewId)), g =>
            Assert.Equal(Enumerable.Range(1, g.Count()).ToArray(), g.Select(v => v.Sequence).OrderBy(n => n).ToArray()));

    // A crew-day with at least three stops, so there is a first, a middle and a last.
    private static IGrouping<(DateOnly Date, int CrewId), Visit> BigCrewDay(List<Visit> week) =>
        week.GroupBy(v => (v.Date, v.CrewId)).First(g => g.Count() >= 3);

    [Fact]
    public async Task MovingToAnotherCrewTheSameDayClosesTheGapAndAppendsAtTheEnd()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IStopMoveRepository>();
        var before = await WeekAsync(sp);
        var source = BigCrewDay(before);
        var middle = source.OrderBy(v => v.Sequence).ElementAt(1);
        var otherCrew = before.Where(v => v.Date == source.Key.Date && v.CrewId != source.Key.CrewId).Select(v => v.CrewId).First();
        var targetBefore = before.Count(v => v.Date == source.Key.Date && v.CrewId == otherCrew);

        Assert.True(await repo.MoveAsync(new StopMove(middle.Id, source.Key.Date, otherCrew)));

        var after = await WeekAsync(sp);
        AssertNumbered(after);
        var moved = after.Single(v => v.Id == middle.Id);
        Assert.Equal(otherCrew, moved.CrewId);
        Assert.Equal(targetBefore + 1, moved.Sequence);
        Assert.Equal(source.Count() - 1, after.Count(v => v.Date == source.Key.Date && v.CrewId == source.Key.CrewId));
    }

    [Fact]
    public async Task MovingToAnotherDayRemovesItFromTheOldDayAndAddsItToTheNewOne()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IStopMoveRepository>();
        var before = await WeekAsync(sp);
        var visit = BigCrewDay(before).First();

        Assert.True(await repo.MoveAsync(new StopMove(visit.Id, Saturday, visit.CrewId)));

        var after = await WeekAsync(sp);
        AssertNumbered(after);
        Assert.Equal(before.Count, after.Count);
        Assert.Equal(Saturday, after.Single(v => v.Id == visit.Id).Date);
        Assert.Equal(1, after.Single(v => v.Id == visit.Id).Sequence);
        Assert.DoesNotContain(after, v => v.Date == visit.Date && v.Id == visit.Id);
    }

    [Fact]
    public async Task OnlyTheTwoAffectedCrewDaysAreRenumbered()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IStopMoveRepository>();
        var before = await WeekAsync(sp);
        var visit = BigCrewDay(before).First();
        var untouched = before.Where(v => !(v.Date == visit.Date && v.CrewId == visit.CrewId)).ToDictionary(v => v.Id, v => (v.Date, v.CrewId, v.Sequence));

        Assert.True(await repo.MoveAsync(new StopMove(visit.Id, Saturday, visit.CrewId)));

        var after = await WeekAsync(sp);
        foreach (var v in after.Where(v => untouched.ContainsKey(v.Id) && v.Id != visit.Id))
            Assert.Equal(untouched[v.Id], (v.Date, v.CrewId, v.Sequence));
    }

    [Fact]
    public async Task AMoveMarksTheStopAsPlacedByHandOnItsNewDayAndSavedChangesStayWithTheOldDay()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IStopMoveRepository>();
        var visit = BigCrewDay(await WeekAsync(sp)).First();
        var factory = sp.GetRequiredService<IDbContextFactory<RoutingDbContext>>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.SavedVisitEdits.Add(new SavedVisitEdit { Date = visit.Date, CustomerId = visit.CustomerId, Notes = "old day note" });
            await db.SaveChangesAsync();
        }

        Assert.True(await repo.MoveAsync(new StopMove(visit.Id, Saturday, visit.CrewId)));

        var status = sp.GetRequiredService<IPlanStatusRepository>();
        var placed = await status.GetHandPlacedAsync(Monday, Saturday);
        Assert.Contains(visit.CustomerId, placed[Saturday]);
        Assert.False(placed.TryGetValue(visit.Date, out var oldDay) && oldDay.Contains(visit.CustomerId));
        var saved = await sp.GetRequiredService<ISavedEditRepository>().GetAsync(visit.Date);
        Assert.DoesNotContain(saved, e => e.CustomerId == visit.CustomerId);
    }

    [Fact]
    public async Task BadMovesAreRefusedAndChangeNothing()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IStopMoveRepository>();
        var before = await WeekAsync(sp);
        var visit = before.First();

        Assert.False(await repo.MoveAsync(new StopMove(visit.Id, Sunday, visit.CrewId)));                 // not a work day
        Assert.False(await repo.MoveAsync(new StopMove(visit.Id, new DateOnly(1980, 1, 1), visit.CrewId))); // outside the calendar
        Assert.False(await repo.MoveAsync(new StopMove(visit.Id, Saturday, 9999)));                       // no such crew
        Assert.False(await repo.MoveAsync(new StopMove(999999, Saturday, visit.CrewId)));                 // no such stop
        Assert.False(await repo.MoveAsync(new StopMove(visit.Id, visit.Date, visit.CrewId)));             // nothing would change

        // The same customer cannot be on one day twice.
        var customerOnOtherDay = before.FirstOrDefault(v => v.Date != visit.Date && v.CustomerId == visit.CustomerId);
        if (customerOnOtherDay is not null)
            Assert.False(await repo.MoveAsync(new StopMove(customerOnOtherDay.Id, visit.Date, customerOnOtherDay.CrewId)));

        var after = await WeekAsync(sp);
        Assert.Equal(before.Select(v => (v.Id, v.Date, v.CrewId, v.Sequence)).OrderBy(t => t.Id),
                     after.Select(v => (v.Id, v.Date, v.CrewId, v.Sequence)).OrderBy(t => t.Id));
    }

    [Fact]
    public async Task MovingUpAndDownSwapsNeighboursAndKeepsTheNumbering()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IStopMoveRepository>();
        var before = await WeekAsync(sp);
        var ordered = BigCrewDay(before).OrderBy(v => v.Sequence).ToList();

        Assert.True(await repo.NudgeAsync(new StopNudge(ordered[1].Id, -1))); // second goes up: first place

        var after = await WeekAsync(sp);
        AssertNumbered(after);
        var now = after.Where(v => v.Date == ordered[0].Date && v.CrewId == ordered[0].CrewId).OrderBy(v => v.Sequence).Select(v => v.Id).ToList();
        Assert.Equal(ordered[1].Id, now[0]);
        Assert.Equal(ordered[0].Id, now[1]);
        Assert.Equal(ordered[2].Id, now[2]);

        Assert.True(await repo.NudgeAsync(new StopNudge(ordered[1].Id, 1))); // and back down
        var back = (await WeekAsync(sp)).Where(v => v.Date == ordered[0].Date && v.CrewId == ordered[0].CrewId).OrderBy(v => v.Sequence).Select(v => v.Id).ToList();
        Assert.Equal(ordered.Select(v => v.Id), back);
    }

    [Fact]
    public async Task TheFirstCannotGoUpTheLastCannotGoDownAndBadInputIsRefused()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IStopMoveRepository>();
        var ordered = BigCrewDay(await WeekAsync(sp)).OrderBy(v => v.Sequence).ToList();

        Assert.False(await repo.NudgeAsync(new StopNudge(ordered[0].Id, -1)));
        Assert.False(await repo.NudgeAsync(new StopNudge(ordered[^1].Id, 1)));
        Assert.False(await repo.NudgeAsync(new StopNudge(ordered[1].Id, 0)));
        Assert.False(await repo.NudgeAsync(new StopNudge(ordered[1].Id, 5)));
        Assert.False(await repo.NudgeAsync(new StopNudge(999999, 1)));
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
