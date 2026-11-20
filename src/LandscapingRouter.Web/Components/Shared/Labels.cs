using LandscapingRouter.Domain;

namespace LandscapingRouter.Web.Components.Shared;

/// <summary>Turns domain values into friendly text for the screens.</summary>
public static class Labels
{
    public static string Frequency(VisitFrequency frequency) => frequency switch
    {
        VisitFrequency.EveryOtherWeek => "Every other week",
        VisitFrequency.TwiceMonthly => "Twice a month",
        VisitFrequency.Monthly => "Monthly",
        VisitFrequency.OneTime => "One-time",
        _ => frequency.ToString()
    };

    public static string FrequencyCss(VisitFrequency frequency) => frequency switch
    {
        VisitFrequency.EveryOtherWeek => "badge-green",
        VisitFrequency.TwiceMonthly => "badge-blue",
        VisitFrequency.Monthly => "badge-purple",
        VisitFrequency.OneTime => "badge-amber",
        _ => ""
    };

    public static string Duration(int minutes)
    {
        var hours = minutes / 60;
        var rest = minutes % 60;
        if (hours == 0) return $"{rest} min";
        return rest == 0 ? $"{hours} h" : $"{hours} h {rest} min";
    }
}
