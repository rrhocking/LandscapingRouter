using System.Globalization;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>Turns availability rows into a short line such as "Mon–Fri 7:00 AM–3:30 PM; Sat 8:00 AM–12:00 PM".</summary>
public static class AvailabilitySummary
{
    private static readonly string[] ShortNames = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    public static string Describe(IEnumerable<EmployeeAvailability> windows)
    {
        var parts = new List<string>();

        // Days that share the same times are written together, in week order (Monday first).
        var groups = windows
            .GroupBy(w => (w.Start, w.End))
            .OrderBy(g => g.Min(w => EmployeeRules.DayOrder(w.Day)))
            .ThenBy(g => g.Key.Start);

        foreach (var group in groups)
        {
            var days = group.Select(w => EmployeeRules.DayOrder(w.Day)).Distinct().Order().ToList();
            parts.Add($"{DayRuns(days)} {Time(group.Key.Start)}\u2013{Time(group.Key.End)}");
        }

        return parts.Count == 0 ? "Not set" : string.Join("; ", parts);
    }

    // 1,2,3,4,5 becomes "Mon–Fri"; 1,3,5 becomes "Mon, Wed, Fri"; 1,2,3,6 becomes "Mon–Wed, Sat".
    // Two days in a row are listed ("Mon, Tue") because a dash would hide that there are only two.
    private static string DayRuns(List<int> days)
    {
        var runs = new List<string>();
        var i = 0;
        while (i < days.Count)
        {
            var j = i;
            while (j + 1 < days.Count && days[j + 1] == days[j] + 1)
                j++;

            if (j - i >= 2)
                runs.Add($"{Name(days[i])}\u2013{Name(days[j])}");
            else
                for (var k = i; k <= j; k++)
                    runs.Add(Name(days[k]));

            i = j + 1;
        }

        return string.Join(", ", runs);
    }

    private static string Name(int dayOrder) => ShortNames[dayOrder % 7];

    private static string Time(TimeOnly time) => time.ToString("h:mm tt", CultureInfo.InvariantCulture);
}
