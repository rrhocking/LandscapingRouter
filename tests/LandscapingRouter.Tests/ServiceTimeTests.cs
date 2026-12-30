using LandscapingRouter.Application;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Tests;

public sealed class ServiceTimeTests
{
    [Theory]
    [InlineData(2026, 11, 1, 30)]   // first day of the winter run
    [InlineData(2026, 12, 25, 30)]
    [InlineData(2027, 1, 31, 30)]   // last day of the winter run
    [InlineData(2026, 10, 31, 40)]  // the day before it starts
    [InlineData(2027, 2, 1, 40)]    // the day after it ends
    [InlineData(2026, 7, 4, 40)]
    public void The_month_of_the_visit_decides_the_time_on_site(int year, int month, int day, int expected)
    {
        Assert.Equal(expected, ServiceTime.ForDate(new DateOnly(year, month, day)));
    }

    [Fact]
    public void Every_month_is_either_30_or_40_and_only_November_to_January_are_30()
    {
        for (var month = 1; month <= 12; month++)
        {
            var expected = month is 11 or 12 or 1 ? 30 : 40;
            Assert.Equal(expected, ServiceTime.ForDate(new DateOnly(2026, month, 15)));
        }
    }

    [Theory]
    [InlineData(40, 2026, 12, 10, 30)]   // the standard time becomes the winter time
    [InlineData(40, 2026, 4, 10, 40)]
    [InlineData(60, 2026, 12, 10, 45)]   // three-quarters of the customer's own time in winter
    [InlineData(60, 2026, 4, 10, 60)]
    [InlineData(5, 2027, 1, 15, 4)]      // 3.75 rounds to 4
    [InlineData(50, 2026, 11, 1, 38)]    // 37.5 rounds away from zero
    [InlineData(50, 2027, 2, 1, 50)]     // the first day after the winter run
    public void Demo_mode_uses_the_customers_usual_time_with_the_winter_rule(int usual, int year, int month, int day, int expected)
    {
        var customer = new Customer { ServiceMinutes = usual };

        Assert.Equal(expected, ServiceTime.MinutesFor(customer, new DateOnly(year, month, day), AppMode.Demo));
    }

    [Fact]
    public void The_standard_demo_time_is_exactly_the_old_two_values()
    {
        var customer = new Customer { ServiceMinutes = ServiceTime.StandardMinutes };

        Assert.Equal(ServiceTime.WinterMinutes, ServiceTime.MinutesFor(customer, new DateOnly(2026, 12, 10), AppMode.Demo));
        Assert.Equal(ServiceTime.StandardMinutes, ServiceTime.MinutesFor(customer, new DateOnly(2026, 4, 10), AppMode.Demo));
    }

    [Fact]
    public void Private_mode_keeps_the_customers_own_time_in_every_month()
    {
        var customer = new Customer { ServiceMinutes = 55 };

        Assert.Equal(55, ServiceTime.MinutesFor(customer, new DateOnly(2026, 12, 10), AppMode.Private));
        Assert.Equal(55, ServiceTime.MinutesFor(customer, new DateOnly(2026, 4, 10), AppMode.Private));
    }
}
