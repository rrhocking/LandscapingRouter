using LandscapingRouter.Application;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Tests;

public class WeekPlannerTests
{
    // Monday, 9 November 2026 is in the 2nd week of its month.
    private static readonly DateOnly SecondWeekMonday = new(2026, 11, 9);
    private static readonly DateOnly FirstWeekMonday = new(2026, 11, 2);

    private static Customer Repeat(int id, VisitFrequency f, DayOfWeek day) =>
        new() { Id = id, Name = $"C{id}", Frequency = f, PreferredDay = day, Latitude = 0, Longitude = id };

    [Fact]
    public void Monthly_customers_are_due_in_the_second_week_only()
    {
        var c = Repeat(1, VisitFrequency.Monthly, DayOfWeek.Tuesday);

        Assert.True(WeekPlanner.IsDue(c, SecondWeekMonday.AddDays(1)));
        Assert.False(WeekPlanner.IsDue(c, FirstWeekMonday.AddDays(1)));
    }

    [Fact]
    public void Twice_monthly_customers_are_due_in_weeks_one_and_three()
    {
        var c = Repeat(1, VisitFrequency.TwiceMonthly, DayOfWeek.Monday);

        Assert.True(WeekPlanner.IsDue(c, FirstWeekMonday));
        Assert.False(WeekPlanner.IsDue(c, SecondWeekMonday));
        Assert.True(WeekPlanner.IsDue(c, FirstWeekMonday.AddDays(14)));
    }

    [Fact]
    public void Every_other_week_customers_alternate_weeks()
    {
        var c = Repeat(1, VisitFrequency.EveryOtherWeek, DayOfWeek.Wednesday);

        var thisWeek = WeekPlanner.IsDue(c, FirstWeekMonday.AddDays(2));
        var nextWeek = WeekPlanner.IsDue(c, FirstWeekMonday.AddDays(9));

        Assert.NotEqual(thisWeek, nextWeek);
    }

    [Fact]
    public void One_time_customers_are_due_only_on_their_date()
    {
        var c = new Customer { Id = 1, Frequency = VisitFrequency.OneTime, OneTimeDate = new DateOnly(2026, 11, 11) };

        Assert.True(WeekPlanner.IsDue(c, new DateOnly(2026, 11, 11)));
        Assert.False(WeekPlanner.IsDue(c, new DateOnly(2026, 11, 12)));
    }

    [Fact]
    public void Inactive_customers_are_never_planned()
    {
        var c = Repeat(1, VisitFrequency.Monthly, DayOfWeek.Tuesday);
        c.IsActive = false;

        var visits = new WeekPlanner(new NearestNeighborRouteSolver())
            .PlanWeek(SecondWeekMonday, [c], new Crew { Id = 1 }, new GeoPoint(0, 0));

        Assert.Empty(visits);
    }

    [Fact]
    public void Planned_visits_are_numbered_in_route_order_within_each_day()
    {
        var a = Repeat(1, VisitFrequency.Monthly, DayOfWeek.Tuesday);
        var b = Repeat(2, VisitFrequency.Monthly, DayOfWeek.Tuesday);

        var visits = new WeekPlanner(new NearestNeighborRouteSolver())
            .PlanWeek(SecondWeekMonday, [b, a], new Crew { Id = 1 }, new GeoPoint(0, 0));

        Assert.Equal(new[] { 1, 2 }, visits.Select(v => v.Sequence));
        Assert.Equal(new[] { 1, 2 }, visits.Select(v => v.CustomerId)); // nearer to the depot (longitude 1) goes first
    }
}
