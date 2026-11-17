using System.Globalization;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>
/// Pure planning logic: given customers, decide who is due each weekday and in what order.
/// No database, no clock, no UI, so it is trivial to unit test.
/// </summary>
public sealed class WeekPlanner(IRouteSolver solver)
{
    public IReadOnlyList<Visit> PlanWeek(DateOnly monday, IReadOnlyList<Customer> customers, Crew crew, GeoPoint depot)
    {
        var visits = new List<Visit>();

        for (var offset = 0; offset < 5; offset++) // Monday to Friday
        {
            var day = monday.AddDays(offset);
            var due = customers.Where(c => c.IsActive && IsDue(c, day)).ToList();
            var ordered = solver.Sequence(due, depot);

            for (var i = 0; i < ordered.Count; i++)
            {
                visits.Add(new Visit
                {
                    CustomerId = ordered[i].Id,
                    CrewId = crew.Id,
                    Date = day,
                    Sequence = i + 1
                });
            }
        }

        return visits;
    }

    /// <summary>
    /// Is this customer due on this date? Simplified rules for version one:
    /// every other week alternates by customer id (a placeholder; real data will store the last visit date),
    /// twice a month = weeks 1 and 3, once a month = week 2.
    /// </summary>
    public static bool IsDue(Customer customer, DateOnly day)
    {
        if (customer.Frequency == VisitFrequency.OneTime)
            return customer.OneTimeDate == day;

        if (customer.PreferredDay != day.DayOfWeek)
            return false;

        var weekOfMonth = (day.Day - 1) / 7 + 1;

        return customer.Frequency switch
        {
            VisitFrequency.EveryOtherWeek =>
                (ISOWeek.GetWeekOfYear(day.ToDateTime(TimeOnly.MinValue)) + customer.Id) % 2 == 0,
            VisitFrequency.TwiceMonthly => weekOfMonth is 1 or 3,
            VisitFrequency.Monthly => weekOfMonth == 2,
            _ => false
        };
    }
}
