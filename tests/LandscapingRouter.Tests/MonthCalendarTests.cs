using LandscapingRouter.Application;
using LandscapingRouter.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public sealed class MonthCalendarTests
{
    private static readonly IReadOnlyDictionary<DateOnly, int> NoHouses = new Dictionary<DateOnly, int>();

    [Fact]
    public void December_2026_has_five_weeks_that_run_Monday_to_Saturday()
    {
        // December 1 is a Tuesday and December 31 a Thursday.
        var month = MonthCalendar.Build(new DateOnly(2026, 12, 15), NoHouses);

        Assert.Equal(new DateOnly(2026, 12, 1), month.FirstOfMonth);
        Assert.Equal(
            new[] { new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 28) },
            month.Weeks.Select(w => w.Monday).ToArray());
        Assert.All(month.Weeks, w =>
        {
            Assert.Equal(6, w.Days.Count);
            Assert.Equal(DayOfWeek.Monday, w.Days[0].Date.DayOfWeek);
            Assert.Equal(DayOfWeek.Saturday, w.Days[5].Date.DayOfWeek);
        });
    }

    [Fact]
    public void Days_from_the_neighbouring_months_are_marked_as_outside()
    {
        var month = MonthCalendar.Build(new DateOnly(2026, 12, 1), NoHouses);

        var first = month.Weeks[0].Days;
        Assert.False(first[0].InMonth);                      // Monday, November 30
        Assert.True(first[1].InMonth);                       // Tuesday, December 1

        var last = month.Weeks[^1].Days;                     // December 28 to January 2
        Assert.True(last[3].InMonth);                        // Thursday, December 31
        Assert.False(last[4].InMonth);                       // Friday, January 1
        Assert.Equal(new DateOnly(2027, 1, 2), last[5].Date);
    }

    [Fact]
    public void A_month_that_starts_on_a_Sunday_does_not_show_an_empty_first_week()
    {
        // February 1, 2026 is a Sunday, and Sunday is not a work day. The week of January 26 would be all January.
        var month = MonthCalendar.Build(new DateOnly(2026, 2, 10), NoHouses);

        Assert.Equal(
            new[] { new DateOnly(2026, 2, 2), new DateOnly(2026, 2, 9), new DateOnly(2026, 2, 16), new DateOnly(2026, 2, 23) },
            month.Weeks.Select(w => w.Monday).ToArray());
        Assert.All(month.Weeks, w => Assert.All(w.Days, d => Assert.True(d.InMonth)));
    }

    [Fact]
    public void A_month_that_ends_on_a_Saturday_stops_there()
    {
        // October 31, 2026 is a Saturday.
        var month = MonthCalendar.Build(new DateOnly(2026, 10, 1), NoHouses);

        Assert.Equal(new DateOnly(2026, 10, 26), month.Weeks[^1].Monday);
        Assert.Equal(new DateOnly(2026, 10, 31), month.Weeks[^1].Days[5].Date);
        Assert.True(month.Weeks[^1].Days[5].InMonth);
    }

    [Fact]
    public void The_visible_range_covers_every_day_the_grid_draws()
    {
        foreach (var month in new[] { new DateOnly(2026, 12, 1), new DateOnly(2026, 2, 1), new DateOnly(2026, 10, 1), new DateOnly(2024, 2, 1) })
        {
            var (from, to) = MonthCalendar.VisibleRange(month);
            var days = MonthCalendar.Build(month, NoHouses).Weeks.SelectMany(w => w.Days).Select(d => d.Date).ToList();

            Assert.All(days, d => Assert.InRange(d, from, to));
            Assert.Equal(DayOfWeek.Monday, from.DayOfWeek);
            Assert.Equal(DayOfWeek.Saturday, to.DayOfWeek);
        }
    }

    [Fact]
    public void House_counts_land_on_their_day_and_missing_days_are_zero()
    {
        var counts = new Dictionary<DateOnly, int>
        {
            [new DateOnly(2026, 12, 3)] = 12,
            [new DateOnly(2026, 12, 4)] = 9,
            [new DateOnly(2026, 11, 30)] = 5   // a greyed day still shows its real count
        };

        var month = MonthCalendar.Build(new DateOnly(2026, 12, 1), counts);

        var days = month.Weeks.SelectMany(w => w.Days).ToDictionary(d => d.Date);
        Assert.Equal(12, days[new DateOnly(2026, 12, 3)].Houses);
        Assert.Equal(9, days[new DateOnly(2026, 12, 4)].Houses);
        Assert.Equal(5, days[new DateOnly(2026, 11, 30)].Houses);
        Assert.Equal(0, days[new DateOnly(2026, 12, 10)].Houses);
    }

    [Fact]
    public void A_weeks_total_adds_up_its_six_days()
    {
        var counts = new Dictionary<DateOnly, int>
        {
            [new DateOnly(2026, 12, 7)] = 4,
            [new DateOnly(2026, 12, 8)] = 6,
            [new DateOnly(2026, 12, 12)] = 1,   // Saturday of the same week
            [new DateOnly(2026, 12, 14)] = 20   // next week
        };

        var month = MonthCalendar.Build(new DateOnly(2026, 12, 1), counts);

        Assert.Equal(11, month.Weeks.Single(w => w.Monday == new DateOnly(2026, 12, 7)).Houses);
        Assert.Equal(20, month.Weeks.Single(w => w.Monday == new DateOnly(2026, 12, 14)).Houses);
        Assert.Equal(0, month.Weeks.Single(w => w.Monday == new DateOnly(2026, 12, 21)).Houses);
    }

    [Fact]
    public void Shifting_moves_by_whole_months_from_the_first_of_the_month()
    {
        Assert.Equal(new DateOnly(2027, 1, 1), MonthCalendar.Shift(new DateOnly(2026, 12, 15), 1));
        Assert.Equal(new DateOnly(2025, 12, 1), MonthCalendar.Shift(new DateOnly(2026, 1, 31), -1));
        Assert.Equal(new DateOnly(2026, 2, 1), MonthCalendar.Shift(new DateOnly(2026, 1, 31), 1));
        Assert.Equal(new DateOnly(2026, 12, 1), MonthCalendar.Shift(new DateOnly(2026, 12, 20), 0));
    }

    [Fact]
    public void Shifting_stops_at_the_first_and_last_month_the_calendar_covers()
    {
        Assert.Equal(MonthCalendar.FirstMonth, MonthCalendar.Shift(new DateOnly(2000, 1, 20), -5));
        Assert.False(MonthCalendar.CanGoBack(new DateOnly(2000, 1, 20)));
        Assert.True(MonthCalendar.CanGoBack(new DateOnly(2000, 2, 1)));

        Assert.Equal(MonthCalendar.LastMonth, MonthCalendar.Shift(new DateOnly(2100, 12, 1), 3));
        Assert.False(MonthCalendar.CanGoForward(new DateOnly(2100, 12, 31)));
        Assert.True(MonthCalendar.CanGoForward(new DateOnly(2100, 11, 1)));
    }

    [Fact]
    public void The_day_link_is_always_written_year_month_day()
    {
        Assert.Equal("day/2026-12-28", MonthCalendar.DayLink(new DateOnly(2026, 12, 28)));
        Assert.Equal("day/2027-01-02", MonthCalendar.DayLink(new DateOnly(2027, 1, 2)));
    }

    [Theory]
    [InlineData("2026-12-28", 2026, 12, 28)]
    [InlineData("2000-01-01", 2000, 1, 1)]
    [InlineData("2100-12-31", 2100, 12, 31)]
    public void A_good_date_in_the_address_is_read(string text, int year, int month, int day) =>
        Assert.Equal(new DateOnly(year, month, day), MonthCalendar.ParseDay(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("tomorrow")]
    [InlineData("2026-13-01")]
    [InlineData("2026-02-30")]
    [InlineData("28/12/2026")]
    [InlineData("2026-12-28 ")]
    [InlineData("2026-1-5")]
    [InlineData("0001-01-01")]
    [InlineData("1999-12-31")]
    [InlineData("2101-01-01")]
    [InlineData("9999-12-31")]
    public void A_bad_date_in_the_address_is_turned_down(string? text) =>
        Assert.Null(MonthCalendar.ParseDay(text));
}

public sealed class VisitCountStorageTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-count-{Guid.NewGuid():N}.db");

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

    [Fact]
    public async Task Each_days_count_matches_the_stops_the_Day_plan_lists_for_that_date()
    {
        await using var sp = await BuildDemoAsync();
        var visits = sp.GetRequiredService<IVisitRepository>();
        var from = new DateOnly(2026, 10, 26);
        var to = new DateOnly(2026, 12, 12);

        var counts = await visits.GetCountsAsync(from, to);

        var anyPlanned = false;
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var onDayPlan = (await visits.GetForDateAsync(day)).Count;
            Assert.Equal(onDayPlan, counts.GetValueOrDefault(day));
            anyPlanned |= onDayPlan > 0;
        }

        Assert.True(anyPlanned, "The demo data should have planned houses in this range.");
        Assert.DoesNotContain(counts, c => c.Value == 0);   // a day with no houses is simply missing
    }

    [Fact]
    public async Task Only_dates_inside_the_range_are_counted_and_both_ends_are_included()
    {
        await using var sp = await BuildDemoAsync();
        var visits = sp.GetRequiredService<IVisitRepository>();
        var wide = await visits.GetCountsAsync(new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 31));
        var busyDay = wide.OrderByDescending(c => c.Value).First().Key;

        var one = await visits.GetCountsAsync(busyDay, busyDay);
        var before = await visits.GetCountsAsync(new DateOnly(2000, 1, 1), busyDay.AddDays(-1));
        var after = await visits.GetCountsAsync(busyDay.AddDays(1), new DateOnly(2100, 12, 31));

        Assert.Equal(wide[busyDay], Assert.Single(one).Value);
        Assert.DoesNotContain(busyDay, before.Keys);
        Assert.DoesNotContain(busyDay, after.Keys);
        Assert.Equal(wide.Values.Sum(), before.Values.Sum() + one.Values.Sum() + after.Values.Sum());
    }

    [Fact]
    public async Task A_range_with_nothing_planned_gives_an_empty_answer()
    {
        await using var sp = await BuildDemoAsync();

        var counts = await sp.GetRequiredService<IVisitRepository>().GetCountsAsync(new DateOnly(2030, 1, 1), new DateOnly(2030, 1, 31));

        Assert.Empty(counts);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _dbFile, _dbFile + "-shm", _dbFile + "-wal" })
            if (File.Exists(f)) File.Delete(f);
    }
}
