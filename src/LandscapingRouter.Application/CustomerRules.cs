using System.Globalization;
using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>What is typed into the customer edit form. Everything starts as text.</summary>
public sealed class CustomerForm
{
    public string Time { get; set; } = "";
    public VisitFrequency Frequency { get; set; }
    public DayOfWeek? UsualDay { get; set; }
    public string ServiceDate { get; set; } = "";
}

/// <summary>The checked values that are safe to save.</summary>
public sealed record CustomerUpdate(int ServiceMinutes, VisitFrequency Frequency, DayOfWeek? PreferredDay, DateOnly? OneTimeDate);

public sealed record CustomerValidation(CustomerUpdate? Update, IReadOnlyList<string> Errors)
{
    public bool IsValid => Update is not null;
}

public static class CustomerRules
{
    /// <summary>The days a crew can be sent: Monday to Saturday.</summary>
    public static readonly IReadOnlyList<DayOfWeek> WorkDays =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
        DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday
    ];

    public static bool IsRepeating(VisitFrequency frequency) => frequency != VisitFrequency.OneTime;

    /// <summary>
    /// Checks the time, how often, and the day that goes with it. A repeat customer needs a usual day. A one-time
    /// customer needs a service date and has no usual day.
    /// </summary>
    public static CustomerValidation Validate(CustomerForm form, DateOnly today)
    {
        var errors = new List<string>();

        var timeText = (form.Time ?? "").Trim();
        if (!int.TryParse(timeText, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
            || minutes < VisitEdits.MinMinutes || minutes > VisitEdits.MaxMinutes)
            errors.Add($"Time must be a whole number of minutes from {VisitEdits.MinMinutes} to {VisitEdits.MaxMinutes}.");

        if (!Enum.IsDefined(form.Frequency))
        {
            errors.Add("Pick how often from the list.");
            return new CustomerValidation(null, errors);
        }

        DayOfWeek? day = null;
        DateOnly? date = null;

        if (IsRepeating(form.Frequency))
        {
            if (form.UsualDay is not { } chosen || !WorkDays.Contains(chosen))
                errors.Add("Pick a usual day, Monday to Saturday.");
            else
                day = chosen;
        }
        else
        {
            var dateText = (form.ServiceDate ?? "").Trim();
            if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                errors.Add("Pick the service date.");
            else if (parsed < today.AddDays(-60) || parsed > today.AddYears(2))
                errors.Add("The service date must be within the last 60 days or the next 2 years.");
            else
                date = parsed;
        }

        return errors.Count > 0
            ? new CustomerValidation(null, errors)
            : new CustomerValidation(new CustomerUpdate(minutes, form.Frequency, day, date), errors);
    }
}
