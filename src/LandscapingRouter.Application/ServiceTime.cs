using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>
/// How long the crew spends at a stop ("time on site").
/// Demo mode uses one seasonal rule for every stop: 30 minutes in November, December and January,
/// 40 minutes in every other month. The month of the visit decides, so the same customer takes 30 minutes
/// on a December visit and 40 on an April one.
/// Private mode keeps each customer's own time, so real customers are never overridden by a demo rule.
/// Pure logic with no database or clock, so it is easy to unit test.
/// </summary>
public static class ServiceTime
{
    public const int WinterMinutes = 30;
    public const int StandardMinutes = 40;

    /// <summary>The seasonal time on site for a visit on this date.</summary>
    public static int ForDate(DateOnly date) => date.Month is 11 or 12 or 1 ? WinterMinutes : StandardMinutes;

    /// <summary>The time on site to show and add up for this customer's visit on this date.</summary>
    public static int MinutesFor(Customer customer, DateOnly date, AppMode mode)
        => mode == AppMode.Demo ? ForDate(date) : customer.ServiceMinutes;
}
