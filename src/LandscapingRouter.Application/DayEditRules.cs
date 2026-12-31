namespace LandscapingRouter.Application;

/// <summary>One stop's saved change: a new time on site, a new note, or both. A null field is not changed.</summary>
public sealed record SavedEdit(int CustomerId, int? Minutes, string? Notes);

public sealed record SavedEditValidation(IReadOnlyList<SavedEdit>? Edits, IReadOnlyList<string> Errors)
{
    public bool IsValid => Edits is not null;
}

/// <summary>
/// Checks the changes to save for one day, on the server, before they reach the database. Whatever the page sent,
/// only whole minutes in range, plain cleaned notes and customers that really have a stop that day get through, so
/// the number of saved rows can never be more than the number of stops.
/// </summary>
public static class DayEditRules
{
    public static SavedEditValidation Validate(DateOnly date, IReadOnlyList<SavedEdit> edits, IReadOnlySet<int> customerIdsOnDay)
    {
        var errors = new List<string>();

        if (date < MonthCalendar.FirstMonth || date >= MonthCalendar.LastMonth.AddMonths(1))
            errors.Add("That date is outside the years the calendar covers.");

        var seen = new HashSet<int>();
        var cleaned = new List<SavedEdit>();

        foreach (var edit in edits)
        {
            if (!customerIdsOnDay.Contains(edit.CustomerId))
            {
                errors.Add("A change was for a customer with no stop on this day.");
                continue;
            }

            if (!seen.Add(edit.CustomerId))
            {
                errors.Add("The same customer was listed twice.");
                continue;
            }

            if (edit.Minutes is { } minutes && (minutes < VisitEdits.MinMinutes || minutes > VisitEdits.MaxMinutes))
            {
                errors.Add($"Time must be a whole number of minutes from {VisitEdits.MinMinutes} to {VisitEdits.MaxMinutes}.");
                continue;
            }

            // The note is cleaned again here: the page's cleaning is a convenience, this one is the rule.
            var note = edit.Notes is null ? null : VisitEdits.CleanNote(edit.Notes);

            // A row that changes nothing is not worth keeping.
            if (edit.Minutes is null && note is null)
                continue;

            cleaned.Add(new SavedEdit(edit.CustomerId, edit.Minutes, note));
        }

        return errors.Count > 0
            ? new SavedEditValidation(null, errors.Distinct().ToList())
            : new SavedEditValidation(cleaned.OrderBy(e => e.CustomerId).ToList(), []);
    }
}
