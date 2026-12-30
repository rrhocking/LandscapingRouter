using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public class CustomerRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 30);

    private static CustomerForm Repeat() => new()
    {
        Time = "45",
        Frequency = VisitFrequency.EveryOtherWeek,
        UsualDay = DayOfWeek.Tuesday
    };

    private static CustomerForm OneTime(string date) => new()
    {
        Time = "30",
        Frequency = VisitFrequency.OneTime,
        UsualDay = DayOfWeek.Friday,   // left over from before: must be dropped
        ServiceDate = date
    };

    [Fact]
    public void A_repeat_customer_needs_time_how_often_and_a_usual_day()
    {
        var result = CustomerRules.Validate(Repeat(), Today);

        Assert.True(result.IsValid);
        Assert.Equal(new CustomerUpdate(45, VisitFrequency.EveryOtherWeek, DayOfWeek.Tuesday, null), result.Update);
    }

    [Fact]
    public void A_repeat_customer_never_keeps_a_service_date()
    {
        var form = Repeat();
        form.ServiceDate = "2026-12-31";

        Assert.Null(CustomerRules.Validate(form, Today).Update!.OneTimeDate);
    }

    [Fact]
    public void A_one_time_customer_needs_a_date_and_loses_the_usual_day()
    {
        var result = CustomerRules.Validate(OneTime("2027-01-12"), Today);

        Assert.Equal(new CustomerUpdate(30, VisitFrequency.OneTime, null, new DateOnly(2027, 1, 12)), result.Update);
    }

    [Theory]
    [InlineData("5", true)]
    [InlineData("480", true)]
    [InlineData(" 60 ", true)]
    [InlineData("4", false)]
    [InlineData("481", false)]
    [InlineData("0", false)]
    [InlineData("-30", false)]
    [InlineData("45.5", false)]
    [InlineData("1e2", false)]
    [InlineData("forty", false)]
    [InlineData("", false)]
    [InlineData("99999999999", false)]
    public void Time_is_whole_minutes_from_5_to_480(string time, bool valid)
    {
        var form = Repeat();
        form.Time = time;

        Assert.Equal(valid, CustomerRules.Validate(form, Today).IsValid);
    }

    [Fact]
    public void A_repeat_customer_without_a_usual_day_is_refused()
    {
        var form = Repeat();
        form.UsualDay = null;

        Assert.Contains("Pick a usual day, Monday to Saturday.", CustomerRules.Validate(form, Today).Errors);
    }

    [Fact]
    public void Sunday_is_not_a_work_day()
    {
        var form = Repeat();
        form.UsualDay = DayOfWeek.Sunday;

        Assert.False(CustomerRules.Validate(form, Today).IsValid);
    }

    [Fact]
    public void An_unknown_frequency_is_refused()
    {
        var form = Repeat();
        form.Frequency = (VisitFrequency)99;

        var result = CustomerRules.Validate(form, Today);

        Assert.False(result.IsValid);
        Assert.Contains("Pick how often from the list.", result.Errors);
    }

    [Theory]
    [InlineData("2027-01-12", true)]
    [InlineData("2026-12-30", true)]   // today
    [InlineData("2026-11-01", true)]   // within the last 60 days
    [InlineData("2026-10-01", false)]  // too long ago
    [InlineData("2028-12-30", true)]   // two years ahead
    [InlineData("2028-12-31", false)]
    [InlineData("12/30/2026", false)]
    [InlineData("", false)]
    [InlineData("not a date", false)]
    public void A_one_time_date_must_be_real_and_close_to_now(string date, bool valid)
    {
        Assert.Equal(valid, CustomerRules.Validate(OneTime(date), Today).IsValid);
    }

    [Fact]
    public void Every_problem_is_reported_at_once()
    {
        var form = Repeat();
        form.Time = "x";
        form.UsualDay = null;

        Assert.Equal(2, CustomerRules.Validate(form, Today).Errors.Count);
    }
}

public sealed class CustomerStorageTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-cust-{Guid.NewGuid():N}.db");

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
    public async Task An_update_saves_time_how_often_and_the_day()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICustomerRepository>();
        var target = (await repo.GetActiveAsync()).First(c => c.Frequency == VisitFrequency.EveryOtherWeek);

        var saved = await repo.UpdateAsync(target.Id, new CustomerUpdate(75, VisitFrequency.Monthly, DayOfWeek.Saturday, null));

        Assert.True(saved);
        var changed = (await repo.GetActiveAsync()).Single(c => c.Id == target.Id);
        Assert.Equal(75, changed.ServiceMinutes);
        Assert.Equal(VisitFrequency.Monthly, changed.Frequency);
        Assert.Equal(DayOfWeek.Saturday, changed.PreferredDay);
        Assert.Null(changed.OneTimeDate);
        Assert.Equal(target.Name, changed.Name);          // nothing else changes
        Assert.Equal(target.Address, changed.Address);
    }

    [Fact]
    public async Task Changing_to_one_time_stores_the_date_and_drops_the_usual_day()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICustomerRepository>();
        var target = (await repo.GetActiveAsync()).First(c => c.PreferredDay is not null);

        Assert.True(await repo.UpdateAsync(target.Id, new CustomerUpdate(40, VisitFrequency.OneTime, null, new DateOnly(2026, 12, 15))));

        var changed = (await repo.GetActiveAsync()).Single(c => c.Id == target.Id);
        Assert.Null(changed.PreferredDay);
        Assert.Equal(new DateOnly(2026, 12, 15), changed.OneTimeDate);
    }

    [Fact]
    public async Task An_unknown_customer_is_refused_and_nothing_else_changes()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<ICustomerRepository>();
        var before = (await repo.GetActiveAsync()).Select(c => (c.Id, c.ServiceMinutes, c.Frequency)).ToList();

        Assert.False(await repo.UpdateAsync(99999, new CustomerUpdate(60, VisitFrequency.Monthly, DayOfWeek.Monday, null)));

        Assert.Equal(before, (await repo.GetActiveAsync()).Select(c => (c.Id, c.ServiceMinutes, c.Frequency)).ToList());
    }

    [Fact]
    public async Task Demo_customers_start_at_the_standard_time()
    {
        await using var sp = await BuildDemoAsync();

        var customers = await sp.GetRequiredService<ICustomerRepository>().GetActiveAsync();

        Assert.All(customers, c => Assert.Equal(ServiceTime.StandardMinutes, c.ServiceMinutes));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _dbFile, _dbFile + "-shm", _dbFile + "-wal" })
            if (File.Exists(f)) File.Delete(f);
    }
}
