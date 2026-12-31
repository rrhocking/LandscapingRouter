namespace LandscapingRouter.Application;

public enum PlanStatus
{
    Draft,
    PartlyConfirmed,
    Confirmed
}

/// <summary>
/// Pure rules for Draft and Confirmed. The status is kept for each day, so a week can be partly confirmed.
/// A day or week with nothing planned has no status.
/// </summary>
public static class PlanStatuses
{
    /// <summary>A week's status from how many of its days are planned and how many of those are confirmed.</summary>
    public static PlanStatus? For(int plannedDays, int confirmedDays)
    {
        if (plannedDays <= 0) return null;
        if (confirmedDays <= 0) return PlanStatus.Draft;
        return confirmedDays >= plannedDays ? PlanStatus.Confirmed : PlanStatus.PartlyConfirmed;
    }

    public static string Label(PlanStatus status, int plannedDays = 0, int confirmedDays = 0) => status switch
    {
        PlanStatus.Confirmed => "Confirmed",
        PlanStatus.PartlyConfirmed => $"Partly confirmed ({confirmedDays} of {plannedDays} days)",
        _ => "Draft"
    };

    public static string Css(PlanStatus status) => status switch
    {
        PlanStatus.Confirmed => "badge-green",
        PlanStatus.PartlyConfirmed => "badge-blue",
        _ => "badge-amber"
    };

    /// <summary>
    /// Whether a list of dates is acceptable to confirm or reopen together: not empty, no repeats, at most one week's
    /// worth, and all inside the years the calendar covers.
    /// </summary>
    public static bool AreValidDates(IReadOnlyList<DateOnly> dates) =>
        dates.Count is > 0 and <= 7
        && dates.Distinct().Count() == dates.Count
        && dates.All(MonthCalendar.IsCovered);
}
