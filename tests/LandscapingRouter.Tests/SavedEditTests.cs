using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public class DayEditRulesTests
{
    private static readonly DateOnly Day = new(2026, 12, 14);
    private static readonly IReadOnlySet<int> OnDay = new HashSet<int> { 1, 2, 3 };

    [Fact]
    public void Good_changes_pass_and_come_back_in_customer_order()
    {
        var result = DayEditRules.Validate(Day, [new SavedEdit(3, 50, null), new SavedEdit(1, null, "Gate code 99")], OnDay);

        Assert.True(result.IsValid);
        Assert.Equal(
            new[] { new SavedEdit(1, null, "Gate code 99"), new SavedEdit(3, 50, null) },
            result.Edits!.ToArray());
    }

    [Fact]
    public void An_empty_list_is_valid_and_means_nothing_is_saved_for_the_day()
    {
        var result = DayEditRules.Validate(Day, [], OnDay);

        Assert.True(result.IsValid);
        Assert.Empty(result.Edits!);
    }

    [Fact]
    public void A_cleared_note_is_kept_because_it_was_cleared_on_purpose()
    {
        var result = DayEditRules.Validate(Day, [new SavedEdit(2, null, "")], OnDay);

        Assert.Equal(new SavedEdit(2, null, ""), Assert.Single(result.Edits!));
    }

    [Fact]
    public void A_change_that_changes_nothing_is_dropped()
    {
        var result = DayEditRules.Validate(Day, [new SavedEdit(2, null, null)], OnDay);

        Assert.True(result.IsValid);
        Assert.Empty(result.Edits!);
    }

    [Fact]
    public void Notes_are_cleaned_and_cut_to_the_limit()
    {
        var typed = "  Back\tgate\r\n" + new string('x', 400);

        var note = Assert.Single(DayEditRules.Validate(Day, [new SavedEdit(1, null, typed)], OnDay).Edits!).Notes!;

        Assert.StartsWith("Backgate", note);
        Assert.Equal(VisitEdits.MaxNoteLength, note.Length);
        Assert.False(note.Any(c => char.IsControl(c)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(481)]
    [InlineData(-30)]
    public void A_time_outside_five_to_four_hundred_eighty_minutes_is_refused(int minutes)
    {
        var result = DayEditRules.Validate(Day, [new SavedEdit(1, minutes, null)], OnDay);

        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(480)]
    public void The_limits_themselves_are_allowed(int minutes) =>
        Assert.True(DayEditRules.Validate(Day, [new SavedEdit(1, minutes, null)], OnDay).IsValid);

    [Fact]
    public void A_customer_with_no_stop_that_day_is_refused()
    {
        var result = DayEditRules.Validate(Day, [new SavedEdit(99, 30, null)], OnDay);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void The_same_customer_twice_is_refused()
    {
        var result = DayEditRules.Validate(Day, [new SavedEdit(1, 30, null), new SavedEdit(1, null, "again")], OnDay);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("1999-12-31")]
    [InlineData("2101-01-01")]
    [InlineData("0001-01-01")]
    public void A_date_outside_the_calendar_years_is_refused(string text)
    {
        var date = DateOnly.ParseExact(text, "yyyy-MM-dd");

        Assert.False(DayEditRules.Validate(date, [], OnDay).IsValid);
    }

    [Fact]
    public void One_bad_change_stops_the_whole_save()
    {
        var result = DayEditRules.Validate(Day, [new SavedEdit(1, 30, null), new SavedEdit(2, 9999, null)], OnDay);

        Assert.False(result.IsValid);
        Assert.Null(result.Edits);
    }
}

public class VisitEditsSavingTests
{
    private static readonly DateOnly Monday = new(2026, 12, 14);
    private static readonly DateOnly Tuesday = new(2026, 12, 15);

    private static Customer Gate() => new() { Id = 7, Name = "Library", Notes = "Gate code 1234" };

    [Fact]
    public void Export_lists_one_days_changes_in_customer_order()
    {
        var edits = new VisitEdits();
        edits.TrySetMinutes(Monday, 9, "60", standardMinutes: 40);
        edits.SetNotes(Monday, Gate(), "Use the side gate");
        edits.TrySetMinutes(Tuesday, 7, "70", standardMinutes: 40);

        var exported = edits.Export(Monday);

        Assert.Equal(
            new[] { new SavedEdit(7, null, "Use the side gate"), new SavedEdit(9, 60, null) },
            exported.ToArray());
    }

    [Fact]
    public void Replace_makes_the_day_match_exactly_and_leaves_other_days_alone()
    {
        var edits = new VisitEdits();
        edits.TrySetMinutes(Monday, 7, "55", standardMinutes: 40);
        edits.TrySetMinutes(Tuesday, 7, "70", standardMinutes: 40);

        edits.Replace(Monday, [new SavedEdit(9, 20, "Saved note")]);

        Assert.Equal(40, edits.Minutes(Monday, 7, 40));              // the old Monday change is gone
        Assert.Equal(20, edits.Minutes(Monday, 9, 40));
        Assert.True(edits.HasNotesEdit(Monday, 9));
        Assert.Equal(70, edits.Minutes(Tuesday, 7, 40));             // Tuesday is untouched
    }

    [Fact]
    public void Replacing_with_nothing_clears_the_day()
    {
        var edits = new VisitEdits();
        edits.TrySetMinutes(Monday, 7, "55", standardMinutes: 40);

        edits.Replace(Monday, []);

        Assert.False(edits.HasEdits(Monday));
    }

    [Fact]
    public void Exported_changes_can_be_put_back_with_Replace()
    {
        var edits = new VisitEdits();
        edits.TrySetMinutes(Monday, 7, "55", standardMinutes: 40);
        edits.SetNotes(Monday, Gate(), "");   // cleared on purpose
        var before = edits.Export(Monday);

        var other = new VisitEdits();
        other.Replace(Monday, before);

        Assert.Equal(before.ToArray(), other.Export(Monday).ToArray());
    }

    [Fact]
    public void A_day_is_seeded_from_the_saved_copy_only_once()
    {
        var edits = new VisitEdits();

        Assert.True(edits.TrySeed(Monday));
        Assert.False(edits.TrySeed(Monday));
        Assert.True(edits.TrySeed(Tuesday));
    }
}

public sealed class SavedEditStorageTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-saved-{Guid.NewGuid():N}.db");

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

    // Two days that have stops, and the customers on the first one.
    private static async Task<(DateOnly Day, DateOnly OtherDay, List<int> Customers)> PickDaysAsync(ServiceProvider sp)
    {
        var visits = sp.GetRequiredService<IVisitRepository>();
        var counts = await visits.GetCountsAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 31));
        var days = counts.Where(c => c.Value >= 3).Select(c => c.Key).OrderBy(d => d).ToList();
        var day = days[0];
        var other = days[1];
        var customers = (await visits.GetForDateAsync(day)).Select(v => v.CustomerId).ToList();
        return (day, other, customers);
    }

    [Fact]
    public async Task Saved_changes_come_back_exactly_as_saved()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ISavedEditRepository>();
        var (day, _, customers) = await PickDaysAsync(sp);
        var edits = new[]
        {
            new SavedEdit(customers[0], 75, null),
            new SavedEdit(customers[1], null, "Park on the street"),
            new SavedEdit(customers[2], 20, "")   // a cleared note is kept
        };

        Assert.True(await repo.ReplaceAsync(day, edits));

        var back = await repo.GetAsync(day);
        Assert.Equal(edits.OrderBy(e => e.CustomerId).ToArray(), back.ToArray());
    }

    [Fact]
    public async Task Saving_again_replaces_what_was_there_and_an_empty_list_removes_it()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ISavedEditRepository>();
        var (day, _, customers) = await PickDaysAsync(sp);

        Assert.True(await repo.ReplaceAsync(day, [new SavedEdit(customers[0], 75, null)]));
        Assert.True(await repo.ReplaceAsync(day, [new SavedEdit(customers[1], 30, null)]));

        var second = Assert.Single(await repo.GetAsync(day));
        Assert.Equal(customers[1], second.CustomerId);

        Assert.True(await repo.ReplaceAsync(day, []));
        Assert.Empty(await repo.GetAsync(day));
    }

    [Fact]
    public async Task One_day_does_not_touch_another()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ISavedEditRepository>();
        var visits = sp.GetRequiredService<IVisitRepository>();
        var (day, other, customers) = await PickDaysAsync(sp);
        var otherCustomer = (await visits.GetForDateAsync(other)).First().CustomerId;

        Assert.True(await repo.ReplaceAsync(other, [new SavedEdit(otherCustomer, 90, null)]));
        Assert.True(await repo.ReplaceAsync(day, [new SavedEdit(customers[0], 75, null)]));
        Assert.True(await repo.ReplaceAsync(day, []));

        Assert.Equal(new SavedEdit(otherCustomer, 90, null), Assert.Single(await repo.GetAsync(other)));
    }

    [Fact]
    public async Task A_customer_with_no_stop_that_day_is_refused_and_nothing_changes()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ISavedEditRepository>();
        var (day, _, customers) = await PickDaysAsync(sp);
        Assert.True(await repo.ReplaceAsync(day, [new SavedEdit(customers[0], 75, null)]));

        var refused = await repo.ReplaceAsync(day, [new SavedEdit(customers[1], 30, null), new SavedEdit(999_999, 30, null)]);

        Assert.False(refused);
        Assert.Equal(new SavedEdit(customers[0], 75, null), Assert.Single(await repo.GetAsync(day)));   // the earlier save survives
    }

    [Fact]
    public async Task A_bad_time_is_refused_and_nothing_changes()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ISavedEditRepository>();
        var (day, _, customers) = await PickDaysAsync(sp);

        Assert.False(await repo.ReplaceAsync(day, [new SavedEdit(customers[0], 1, null)]));

        Assert.Empty(await repo.GetAsync(day));
    }

    [Fact]
    public async Task A_day_with_no_stops_cannot_hold_saved_changes()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ISavedEditRepository>();
        var (_, _, customers) = await PickDaysAsync(sp);
        var empty = new DateOnly(2030, 1, 7);

        Assert.False(await repo.ReplaceAsync(empty, [new SavedEdit(customers[0], 30, null)]));
        Assert.True(await repo.ReplaceAsync(empty, []));
        Assert.Empty(await repo.GetAsync(empty));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _dbFile, _dbFile + "-shm", _dbFile + "-wal" })
            if (File.Exists(f)) File.Delete(f);
    }
}
