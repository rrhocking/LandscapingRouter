using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>
/// How long the crew spends at a stop ("time on site").
/// Each customer has a usual time (40 minutes for the demo customers until someone edits it). Demo mode adds a seasonal
/// rule on top: a visit in November, December or January takes three-quarters of the usual time (30 of 40 minutes),
/// and every other month takes the usual time. The month of the visit decides.
/// Private mode always uses the customer's own time, so real customers are never changed by a demo rule.
/// Pure logic with no database or clock, so it is easy to unit test.
/// </summary>
public static class ServiceTime
{
    public const int WinterMinutes = 30;
    public const int StandardMinutes = 40;

    /// <summary>The seasonal time on site for a visit on this date.</summary>
    public static int ForDate(DateOnly date) => date.Month is 11 or 12 or 1 ? WinterMinutes : StandardMinutes;

    /// <summary>The usual time with the winter rule applied: three-quarters of it from November to January.</summary>
    public static int SeasonalMinutes(int usualMinutes, DateOnly date)
        => date.Month is 11 or 12 or 1
            ? (int)Math.Round(usualMinutes * (double)WinterMinutes / StandardMinutes, MidpointRounding.AwayFromZero)
            : usualMinutes;

    /// <summary>The time on site to show and add up for this customer's visit on this date.</summary>
    public static int MinutesFor(Customer customer, DateOnly date, AppMode mode)
        => mode == AppMode.Demo ? SeasonalMinutes(customer.ServiceMinutes, date) : customer.ServiceMinutes;
}
