using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public class OutcomeRuleTests
{
    private static readonly DateOnly Day = new(2026, 11, 10);

    private static OutcomeValidation Check(OutcomeChoice choice, string? reason = null, string? minutes = null, DateOnly? date = null) =>
        OutcomeRules.Validate(new OutcomeForm(date ?? Day, 1, choice, reason, minutes));

    [Fact]
    public void CompletedKeepsTheActualMinutesWhenGiven()
    {
        var done = Check(OutcomeChoice.Completed, minutes: " 45 ");

        Assert.True(done.IsValid);
        Assert.Equal(new StopOutcome(OutcomeStatus.Completed, null, 45), done.Outcome);
        Assert.Null(Check(OutcomeChoice.Completed).Outcome!.ActualMinutes); // minutes are optional
    }

    [Theory]
    [InlineData("0")]
    [InlineData("481")]
    [InlineData("-5")]
    [InlineData("1.5")]
    [InlineData("abc")]
    [InlineData("99999999999")]
    public void BadActualMinutesAreRefused(string typed)
    {
        var result = Check(OutcomeChoice.Completed, minutes: typed);

        Assert.False(result.IsValid);
        Assert.Null(result.Outcome);
    }

    [Fact]
    public void SkippedNeedsACleanedReasonOfLimitedLength()
    {
        var ok = Check(OutcomeChoice.Skipped, reason: "  Gate\tlocked\r\n ");
        Assert.True(ok.IsValid);
        Assert.Equal("Gatelocked", ok.Outcome!.Reason); // control characters are removed, ends trimmed

        Assert.False(Check(OutcomeChoice.Skipped, reason: "   ").IsValid);
        Assert.False(Check(OutcomeChoice.Skipped, reason: null).IsValid);
        Assert.False(Check(OutcomeChoice.Skipped, reason: new string('x', OutcomeRules.MaxReasonLength + 1)).IsValid);
        Assert.True(Check(OutcomeChoice.Skipped, reason: new string('x', OutcomeRules.MaxReasonLength)).IsValid);
    }

    [Fact]
    public void ClearAndBadChoicesAndDatesBehave()
    {
        Assert.True(Check(OutcomeChoice.Clear).Clear);
        Assert.False(Check((OutcomeChoice)99).IsValid);
        Assert.False(Check(OutcomeChoice.Completed, date: new DateOnly(1980, 1, 1)).IsValid);
    }

    [Fact]
    public void SymbolsInAReasonAreKeptAsTextForTheScreenToEncode()
    {
        var result = Check(OutcomeChoice.Skipped, reason: "Tom & Jerry <b> \"gate\"");

        Assert.Equal("Tom & Jerry <b> \"gate\"", result.Outcome!.Reason);
    }

    [Fact]
    public void LabelsSayWhatHappened()
    {
        Assert.Equal("Completed (45 min)", OutcomeRules.Label(new StopOutcome(OutcomeStatus.Completed, null, 45)));
        Assert.Equal("Completed", OutcomeRules.Label(new StopOutcome(OutcomeStatus.Completed, null, null)));
        Assert.Equal("Skipped: rain", OutcomeRules.Label(new StopOutcome(OutcomeStatus.Skipped, "rain", null)));
        Assert.Contains("rain", OutcomeRules.Label(new StopOutcome(OutcomeStatus.Rescheduled, "rain", null)));
    }

    [Fact]
    public void TheMonthCalendarShowsCompletedAgainstPlannedAndDone()
    {
        var tuesday = new DateOnly(2026, 12, 29);
        var wednesday = new DateOnly(2026, 12, 30);
        var houses = new Dictionary<DateOnly, int> { [tuesday] = 8, [wednesday] = 4 };
        var completed = new Dictionary<DateOnly, int> { [tuesday] = 5, [wednesday] = 4 };

        var calendar = MonthCalendar.Build(new DateOnly(2026, 12, 1), houses, null, completed);

        var week = calendar.Weeks.Single(w => w.Monday == new DateOnly(2026, 12, 28));
        var tue = week.Days.Single(d => d.Date == tuesday);
        var wed = week.Days.Single(d => d.Date == wednesday);
        Assert.Equal(5, tue.Completed);
        Assert.False(tue.IsDone);
        Assert.True(wed.IsDone);
        Assert.Equal(9, week.Completed);
        Assert.False(week.Days.Single(d => d.Date == new DateOnly(2026, 12, 28)).IsDone); // nothing planned is not "done"
    }
}

public sealed class OutcomeStorageTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-outcome-{Guid.NewGuid():N}.db");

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
    private static readonly GeoPoint Depot = new(34.0232, -84.3616);

    private static async Task<List<Visit>> WeekAsync(ServiceProvider sp) =>
        (await sp.GetRequiredService<IVisitRepository>().GetForRangeAsync(Monday, Saturday)).ToList();

    private static async Task<(Visit First, Visit Second)> TwoStopsOnOneDayAsync(ServiceProvider sp)
    {
        var day = (await WeekAsync(sp)).GroupBy(v => v.Date).First(g => g.Count() >= 2).OrderBy(v => v.Id).ToList();
        return (day[0], day[1]);
    }

    [Fact]
    public async Task MarkingCompletedAndSkippedIsKeptAndCounted()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IOutcomeRepository>();
        var (a, b) = await TwoStopsOnOneDayAsync(sp);

        var done = await repo.SetAsync(new OutcomeForm(a.Date, a.CustomerId, OutcomeChoice.Completed, null, "50"));
        var skipped = await repo.SetAsync(new OutcomeForm(b.Date, b.CustomerId, OutcomeChoice.Skipped, "Gate locked", null));

        Assert.True(done.Saved);
        Assert.True(skipped.Saved);
        var marks = (await repo.GetRangeAsync(Monday, Saturday))[a.Date];
        Assert.Equal(new StopOutcome(OutcomeStatus.Completed, null, 50), marks[a.CustomerId]);
        Assert.Equal(new StopOutcome(OutcomeStatus.Skipped, "Gate locked", null), marks[b.CustomerId]);
        Assert.Equal(1, (await repo.GetCompletedCountsAsync(Monday, Saturday))[a.Date]); // skipped is not completed
    }

    [Fact]
    public async Task MarkingAgainReplacesTheMarkAndClearRemovesIt()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IOutcomeRepository>();
        var (a, _) = await TwoStopsOnOneDayAsync(sp);

        await repo.SetAsync(new OutcomeForm(a.Date, a.CustomerId, OutcomeChoice.Completed, null, null));
        await repo.SetAsync(new OutcomeForm(a.Date, a.CustomerId, OutcomeChoice.Skipped, "Rain", null));
        Assert.Equal(OutcomeStatus.Skipped, (await repo.GetRangeAsync(Monday, Saturday))[a.Date][a.CustomerId].Status);

        await repo.SetAsync(new OutcomeForm(a.Date, a.CustomerId, OutcomeChoice.Clear, null, null));
        Assert.False((await repo.GetRangeAsync(Monday, Saturday)).TryGetValue(a.Date, out var left) && left.ContainsKey(a.CustomerId));
    }

    [Fact]
    public async Task BadInputAndStopsThatDoNotExistAreRefusedAndNothingChanges()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IOutcomeRepository>();
        var (a, _) = await TwoStopsOnOneDayAsync(sp);

        Assert.False((await repo.SetAsync(new OutcomeForm(a.Date, a.CustomerId, OutcomeChoice.Skipped, "", null))).Saved);    // reason needed
        Assert.False((await repo.SetAsync(new OutcomeForm(a.Date, a.CustomerId, OutcomeChoice.Completed, null, "9999"))).Saved);
        Assert.False((await repo.SetAsync(new OutcomeForm(a.Date, 999999, OutcomeChoice.Completed, null, null))).Saved);       // no such customer
        Assert.False((await repo.SetAsync(new OutcomeForm(Saturday, a.CustomerId, OutcomeChoice.Completed, null, null))).Saved); // no stop that day

        Assert.Empty(await repo.GetRangeAsync(Monday, Saturday));
    }

    [Fact]
    public async Task ASkippedStopKeepsItsReasonWhenMovedToAnotherDayAndACompletedOneCannotMove()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IOutcomeRepository>();
        var moves = sp.GetRequiredService<IStopMoveRepository>();
        var (skippedStop, doneStop) = await TwoStopsOnOneDayAsync(sp);
        await repo.SetAsync(new OutcomeForm(skippedStop.Date, skippedStop.CustomerId, OutcomeChoice.Skipped, "Rain", null));
        await repo.SetAsync(new OutcomeForm(doneStop.Date, doneStop.CustomerId, OutcomeChoice.Completed, null, "40"));

        Assert.False(await moves.MoveAsync(new StopMove(doneStop.Id, Saturday, doneStop.CrewId)));  // done stays where it is
        Assert.True(await moves.MoveAsync(new StopMove(skippedStop.Id, Saturday, skippedStop.CrewId)));

        var all = await repo.GetRangeAsync(Monday, Saturday);
        var moved = all[Saturday][skippedStop.CustomerId];
        Assert.Equal(OutcomeStatus.Rescheduled, moved.Status);
        Assert.Equal("Rain", moved.Reason);
        Assert.False(all.TryGetValue(skippedStop.Date, out var oldDay) && oldDay.ContainsKey(skippedStop.CustomerId));
        Assert.Equal(OutcomeStatus.Completed, all[doneStop.Date][doneStop.CustomerId].Status);
        Assert.False((await repo.GetCompletedCountsAsync(Saturday, Saturday)).ContainsKey(Saturday)); // planned again is not done
    }

    [Fact]
    public async Task ReProposingNeverPlansOverCompletedOrSkippedStops()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IOutcomeRepository>();
        var service = sp.GetRequiredService<ProposalService>();
        var (a, b) = await TwoStopsOnOneDayAsync(sp);
        await repo.SetAsync(new OutcomeForm(a.Date, a.CustomerId, OutcomeChoice.Completed, null, "35"));
        await repo.SetAsync(new OutcomeForm(b.Date, b.CustomerId, OutcomeChoice.Skipped, "Rain", null));
        var crewA = a.CrewId;
        var crewB = b.CrewId;

        var result = await service.ProposeAsync(new ProposalRequest(Monday, null, ProposalMode.KeepMyChanges), Depot);

        Assert.True(result.Success, result.Message);
        var after = await WeekAsync(sp);
        Assert.Equal(crewA, after.Single(v => v.Date == a.Date && v.CustomerId == a.CustomerId).CrewId);
        Assert.Equal(crewB, after.Single(v => v.Date == b.Date && v.CustomerId == b.CustomerId).CrewId);
        var marks = (await repo.GetRangeAsync(Monday, Saturday))[a.Date];
        Assert.Equal(OutcomeStatus.Completed, marks[a.CustomerId].Status);
        Assert.Equal(35, marks[a.CustomerId].ActualMinutes);
        Assert.Equal(OutcomeStatus.Skipped, marks[b.CustomerId].Status);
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
