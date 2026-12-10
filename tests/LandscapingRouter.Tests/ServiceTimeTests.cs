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

    [Fact]
    public void Demo_mode_ignores_the_customers_own_time()
    {
        var customer = new Customer { ServiceMinutes = 55 };

        Assert.Equal(30, ServiceTime.MinutesFor(customer, new DateOnly(2026, 12, 10), AppMode.Demo));
        Assert.Equal(40, ServiceTime.MinutesFor(customer, new DateOnly(2026, 4, 10), AppMode.Demo));
    }

    [Fact]
    public void Private_mode_keeps_the_customers_own_time_in_every_month()
    {
        var customer = new Customer { ServiceMinutes = 55 };

        Assert.Equal(55, ServiceTime.MinutesFor(customer, new DateOnly(2026, 12, 10), AppMode.Private));
        Assert.Equal(55, ServiceTime.MinutesFor(customer, new DateOnly(2026, 4, 10), AppMode.Private));
    }
}
