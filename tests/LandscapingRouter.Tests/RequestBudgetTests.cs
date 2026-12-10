using LandscapingRouter.Infrastructure;

namespace LandscapingRouter.Tests;

public class RequestBudgetTests
{
    [Fact]
    public void The_per_minute_limit_blocks_and_then_frees_up()
    {
        var clock = new ManualClock();
        var budget = new RequestBudget(perMinute: 2, perDay: 100, clock);

        Assert.True(budget.TryTake());
        Assert.True(budget.TryTake());
        Assert.False(budget.TryTake());

        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.True(budget.TryTake());
    }

    [Fact]
    public void The_per_day_limit_holds_even_after_the_minute_passes_and_resets_after_a_day()
    {
        var clock = new ManualClock();
        var budget = new RequestBudget(perMinute: 10, perDay: 3, clock);

        Assert.True(budget.TryTake());
        Assert.True(budget.TryTake());
        Assert.True(budget.TryTake());

        clock.Advance(TimeSpan.FromHours(1));
        Assert.False(budget.TryTake());

        clock.Advance(TimeSpan.FromHours(24));
        Assert.True(budget.TryTake());
    }

    [Fact]
    public void A_refused_request_is_not_counted()
    {
        var clock = new ManualClock();
        var budget = new RequestBudget(perMinute: 1, perDay: 2, clock);

        Assert.True(budget.TryTake());
        Assert.False(budget.TryTake()); // refused: the minute is used up
        Assert.False(budget.TryTake()); // refused again, and still not counted against the day

        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.True(budget.TryTake());  // the day's second request, so the refusals cost nothing
    }
}
