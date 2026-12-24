using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using LandscapingRouter.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LandscapingRouter.Tests;

public sealed class EmployeeStorageTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), $"router-emp-{Guid.NewGuid():N}.db");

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

    private static EmployeeUpdate UpdateFor(Employee e, Action<EmployeeUpdateBuilder>? change = null)
    {
        var b = new EmployeeUpdateBuilder(e);
        change?.Invoke(b);
        return b.Build();
    }

    private sealed class EmployeeUpdateBuilder(Employee e)
    {
        public string FirstName = e.FirstName;
        public string LastName = e.LastName;
        public string JobTitle = e.JobTitle;
        public string? Phone = e.Phone;
        public string? Email = e.Email;
        public DateOnly HireDate = e.HireDate;
        public bool Active = e.Active;
        public string? Notes = e.Notes;
        public int? CrewId = e.CrewId;
        public List<AvailabilityWindow> Windows = e.Availability
            .Select(a => new AvailabilityWindow(a.Day, a.Start, a.End)).ToList();

        public EmployeeUpdate Build() =>
            new(FirstName, LastName, JobTitle, Phone, Email, HireDate, Active, Notes, CrewId, Windows);
    }

    [Fact]
    public async Task Demo_mode_seeds_fifteen_made_up_employees()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IEmployeeRepository>();

        var all = await repo.GetAllAsync();

        Assert.Equal(15, all.Count);
        Assert.Equal(15, all.Select(e => e.FullName).Distinct().Count());
        Assert.Contains(all, e => e.Active);
        Assert.Contains(all, e => !e.Active);
        Assert.All(all, e =>
        {
            Assert.Matches(@"^404-555-01\d\d$", e.Phone);        // 555-01xx numbers are reserved for fiction
            Assert.EndsWith("@example.com", e.Email);            // example.com is reserved for examples
            Assert.True(e.HireDate <= new DateOnly(2026, 11, 11));
            Assert.NotEmpty(e.Availability);
            Assert.Contains(e.JobTitle, JobTitles.All);
        });
        var crew = (await repo.GetCrewsAsync()).Single(c => c.Name == "Crew 1");
        Assert.Equal(2, all.Count(e => e.CrewId == crew.Id));
    }

    [Fact]
    public async Task Employees_come_back_sorted_by_last_then_first_name()
    {
        await using var sp = await BuildDemoAsync();

        var all = await sp.GetRequiredService<IEmployeeRepository>().GetAllAsync();

        var sorted = all.OrderBy(e => e.LastName, StringComparer.Ordinal).ThenBy(e => e.FirstName, StringComparer.Ordinal).ToList();
        Assert.Equal(sorted.Select(e => e.EmployeeId), all.Select(e => e.EmployeeId));
    }

    [Fact]
    public async Task An_update_is_saved_and_the_availability_is_replaced()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IEmployeeRepository>();
        var target = (await repo.GetAllAsync()).First(e => e.Active);
        var before = (await repo.GetAllAsync()).Count;

        var update = UpdateFor(target, b =>
        {
            b.Notes = "Changed in a test";
            b.Active = false;
            b.Windows = [new AvailabilityWindow(DayOfWeek.Sunday, new TimeOnly(9, 0), new TimeOnly(11, 30))];
        });
        var saved = await repo.UpdateAsync(target.EmployeeId, update);

        Assert.True(saved);
        var after = await repo.GetAllAsync();
        Assert.Equal(before, after.Count);
        var changed = after.Single(e => e.EmployeeId == target.EmployeeId);
        Assert.Equal("Changed in a test", changed.Notes);
        Assert.False(changed.Active);
        var window = Assert.Single(changed.Availability);
        Assert.Equal(DayOfWeek.Sunday, window.Day);
        Assert.Equal(new TimeOnly(11, 30), window.End);
    }

    [Fact]
    public async Task Clearing_the_crew_is_allowed()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IEmployeeRepository>();
        var onCrew = (await repo.GetAllAsync()).First(e => e.CrewId is not null);

        Assert.True(await repo.UpdateAsync(onCrew.EmployeeId, UpdateFor(onCrew, b => b.CrewId = null)));

        Assert.Null((await repo.GetAllAsync()).Single(e => e.EmployeeId == onCrew.EmployeeId).CrewId);
    }

    [Fact]
    public async Task An_unknown_employee_or_crew_is_refused_and_nothing_changes()
    {
        await using var sp = await BuildDemoAsync();
        var repo = sp.GetRequiredService<IEmployeeRepository>();
        var target = (await repo.GetAllAsync()).First();

        Assert.False(await repo.UpdateAsync(99999, UpdateFor(target)));
        Assert.False(await repo.UpdateAsync(target.EmployeeId, UpdateFor(target, b => b.CrewId = 99999)));

        var again = (await repo.GetAllAsync()).Single(e => e.EmployeeId == target.EmployeeId);
        Assert.Equal(target.Notes, again.Notes);
        Assert.Equal(target.CrewId, again.CrewId);
    }

    [Fact]
    public async Task Every_start_wipes_edits_and_seeds_again()
    {
        await using (var first = await BuildDemoAsync())
        {
            var repo = first.GetRequiredService<IEmployeeRepository>();
            var target = (await repo.GetAllAsync()).First();
            await repo.UpdateAsync(target.EmployeeId, UpdateFor(target, b => b.Notes = "temporary"));
        }
        SqliteConnection.ClearAllPools();

        await using var second = await BuildDemoAsync();
        var all = await second.GetRequiredService<IEmployeeRepository>().GetAllAsync();

        Assert.Equal(15, all.Count);
        Assert.DoesNotContain(all, e => e.Notes == "temporary");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _dbFile, _dbFile + "-shm", _dbFile + "-wal" })
            if (File.Exists(f)) File.Delete(f);
    }
}
