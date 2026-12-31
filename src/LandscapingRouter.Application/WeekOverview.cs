using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>One crew's share of one day.</summary>
public sealed record CrewShare(int CrewId, string CrewName, int Houses, int Minutes);

/// <summary>One day of the week at a glance. A day with nothing planned has no houses and no crews.</summary>
public sealed record DaySummary(DateOnly Date, int Houses, int Minutes, IReadOnlyList<CrewShare> Crews)
{
    public bool IsPlanned => Houses > 0;
}

/// <summary>The week page's Overview: Monday to Saturday, with the houses, time on site and crews of each day.</summary>
public sealed record WeekSummary(DateOnly Monday, IReadOnlyList<DaySummary> Days)
{
    public int Houses => Days.Sum(d => d.Houses);
    public int Minutes => Days.Sum(d => d.Minutes);
}

/// <summary>Pure rules that add up a week's visits for the Overview tab.</summary>
public static class WeekOverview
{
    public const int DaysPerWeek = MonthCalendar.DaysPerWeek;

    /// <summary>
    /// Always six days, Monday to Saturday, even when some have nothing planned. Visits on other dates are ignored.
    /// <paramref name="minutesFor"/> says how long a visit takes on site, so the page can include saved or edited times.
    /// </summary>
    public static WeekSummary Build(DateOnly monday, IEnumerable<Visit> visits, Func<Visit, int> minutesFor)
    {
        var byDate = visits.GroupBy(v => v.Date).ToDictionary(g => g.Key, g => g.ToList());
        var days = new List<DaySummary>(DaysPerWeek);

        for (var offset = 0; offset < DaysPerWeek; offset++)
        {
            var date = monday.AddDays(offset);
            var onDay = byDate.GetValueOrDefault(date) ?? [];

            var crews = onDay
                .GroupBy(v => v.CrewId)
                .OrderBy(g => g.Key)
                .Select(g => new CrewShare(g.Key, g.First().Crew?.Name ?? $"Crew {g.Key}", g.Count(), g.Sum(minutesFor)))
                .ToList();

            days.Add(new DaySummary(date, onDay.Count, onDay.Sum(minutesFor), crews));
        }

        return new WeekSummary(monday, days);
    }
}
