using System.Globalization;

namespace LandscapingRouter.Application;

/// <summary>One day in the month grid. <see cref="InMonth"/> is false for the greyed days that only fill out a week.</summary>
public sealed record CalendarDay(DateOnly Date, bool InMonth, int Houses, bool Confirmed = false, int Completed = 0)
{
    /// <summary>True when the day has houses planned and every one of them is completed.</summary>
    public bool IsDone => Houses > 0 && Completed >= Houses;

    /// <summary>Draft or Confirmed for a day with houses planned; null when nothing is planned.</summary>
    public PlanStatus? Status => Houses > 0 ? (Confirmed ? PlanStatus.Confirmed : PlanStatus.Draft) : null;
}

/// <summary>One row of the grid: a week, Monday to Saturday.</summary>
public sealed record CalendarWeek(DateOnly Monday, IReadOnlyList<CalendarDay> Days)
{
    /// <summary>Every house planned in this row, including the greyed days at the edge of the month.</summary>
    public int Houses => Days.Sum(d => d.Houses);

    /// <summary>How many of the row's planned houses are completed.</summary>
    public int Completed => Days.Sum(d => Math.Min(d.Completed, d.Houses));

    public int PlannedDays => Days.Count(d => d.Houses > 0);

    public int ConfirmedDays => Days.Count(d => d.Houses > 0 && d.Confirmed);

    /// <summary>Draft, partly confirmed or confirmed for the row; null when nothing in it is planned.</summary>
    public PlanStatus? Status => PlanStatuses.For(PlannedDays, ConfirmedDays);
}

public sealed record CalendarMonth(DateOnly FirstOfMonth, IReadOnlyList<CalendarWeek> Weeks);

/// <summary>
/// Pure rules for the month calendar: which weeks the grid shows and how the planned houses are added to each day.
/// No database and no clock, so it is easy to unit test. The grid shows Monday to Saturday, the days work is planned.
/// </summary>
public static class MonthCalendar
{
    // The page cannot be pushed past these months, which keeps every date it builds well inside what a date can hold.
    public static readonly DateOnly FirstMonth = new(2000, 1, 1);
    public static readonly DateOnly LastMonth = new(2100, 12, 1);

    public const int DaysPerWeek = 6;

    public static DateOnly FirstOf(DateOnly date) => new(date.Year, date.Month, 1);

    /// <summary>The first day of the month <paramref name="months"/> away, held between <see cref="FirstMonth"/> and <see cref="LastMonth"/>.</summary>
    public static DateOnly Shift(DateOnly month, int months)
    {
        var first = FirstOf(month);

        // Work in whole months so the answer never depends on how long a month is, and never goes past the limits.
        var index = first.Year * 12 + (first.Month - 1) + months;
        var low = FirstMonth.Year * 12 + (FirstMonth.Month - 1);
        var high = LastMonth.Year * 12 + (LastMonth.Month - 1);
        index = Math.Clamp(index, low, high);

        return new DateOnly(index / 12, index % 12 + 1, 1);
    }

    public static bool CanGoBack(DateOnly month) => FirstOf(month) > FirstMonth;

    public static bool CanGoForward(DateOnly month) => FirstOf(month) < LastMonth;

    /// <summary>The first and last day the grid shows for this month, so the page can ask for all the counts at once.</summary>
    public static (DateOnly From, DateOnly To) VisibleRange(DateOnly month)
    {
        var first = FirstOf(month);
        var last = first.AddMonths(1).AddDays(-1);

        var from = WeekRules.MondayOf(first);
        var to = WeekRules.MondayOf(last).AddDays(DaysPerWeek - 1); // that week's Saturday
        return (from, to);
    }

    /// <summary>
    /// The weeks to draw for a month. A week is left out when none of its Monday-to-Saturday days is in the month,
    /// which happens when the month starts on a Sunday. <paramref name="houses"/> is the number of planned houses for each date
    /// that has any; a missing date means none. <paramref name="confirmed"/> holds the dates whose plan is confirmed, and <paramref name="completed"/> how many stops are completed on each date.
    /// </summary>
    public static CalendarMonth Build(DateOnly month, IReadOnlyDictionary<DateOnly, int> houses, IReadOnlySet<DateOnly>? confirmed = null, IReadOnlyDictionary<DateOnly, int>? completed = null)
    {
        var first = FirstOf(month);
        var (from, to) = VisibleRange(first);
        var weeks = new List<CalendarWeek>();

        for (var monday = from; monday <= to; monday = monday.AddDays(7))
        {
            var days = new List<CalendarDay>(DaysPerWeek);
            for (var offset = 0; offset < DaysPerWeek; offset++)
            {
                var date = monday.AddDays(offset);
                var inMonth = date.Year == first.Year && date.Month == first.Month;
                days.Add(new CalendarDay(date, inMonth, houses.GetValueOrDefault(date), confirmed?.Contains(date) ?? false, completed?.GetValueOrDefault(date) ?? 0));
            }

            if (days.Any(d => d.InMonth))
                weeks.Add(new CalendarWeek(monday, days));
        }

        return new CalendarMonth(first, weeks);
    }

    /// <summary>The address of the Day plan page for a date. The date is always written the same way, whatever the computer's language.</summary>
    public static string DayLink(DateOnly date) =>
        "day/" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The address of the week page for the week that holds a date (Sunday belongs to the week before it).</summary>
    public static string WeekLink(DateOnly date) =>
        "week/" + WeekRules.MondayOf(date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The address of the week page opened on one day's tab.</summary>
    public static string WeekDayLink(DateOnly date) =>
        WeekLink(date) + "?day=" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads a date from the address of the Day plan page. Anything that is not a real date written yyyy-MM-dd, or that
    /// falls outside the years the calendar covers, gives null, so a made-up address can never push the page into an
    /// impossible date.
    /// </summary>
    public static DateOnly? ParseDay(string? text)
    {
        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return null;

        return IsCovered(date) ? date : null;
    }

    /// <summary>Whether a date falls in the years the calendar covers (January 2000 to December 2100).</summary>
    public static bool IsCovered(DateOnly date) => date >= FirstMonth && date < LastMonth.AddMonths(1);
}
