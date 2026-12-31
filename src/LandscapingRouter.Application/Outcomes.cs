using System.Globalization;

namespace LandscapingRouter.Application;

public enum OutcomeStatus
{
    Completed,
    Skipped,

    /// <summary>Skipped on an earlier day and planned again on this one. The reason is kept.</summary>
    Rescheduled
}

/// <summary>What happened at a stop. A stop with no outcome is just planned.</summary>
public sealed record StopOutcome(OutcomeStatus Status, string? Reason, int? ActualMinutes);

public enum OutcomeChoice
{
    Completed,
    Skipped,

    /// <summary>Puts the stop back to "not done yet".</summary>
    Clear
}

/// <summary>What is chosen and typed for one stop. Everything typed starts as text.</summary>
public sealed record OutcomeForm(DateOnly Date, int CustomerId, OutcomeChoice Choice, string? Reason, string? Minutes);

public sealed record OutcomeValidation(StopOutcome? Outcome, bool Clear, IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

public static class OutcomeRules
{
    public const int MaxReasonLength = 200;
    public const int MinMinutes = 1;
    public const int MaxMinutes = 480;

    /// <summary>
    /// Checks what was typed. A completed stop may have the minutes really spent (a whole number from 1 to 480). A skipped
    /// stop needs a reason (plain text, at most 200 characters). Choosing Clear removes the outcome.
    /// </summary>
    public static OutcomeValidation Validate(OutcomeForm form)
    {
        var errors = new List<string>();

        if (!MonthCalendar.IsCovered(form.Date))
            errors.Add("That day is not in the calendar.");

        switch (form.Choice)
        {
            case OutcomeChoice.Clear:
                return errors.Count > 0
                    ? new OutcomeValidation(null, false, errors)
                    : new OutcomeValidation(null, true, errors);

            case OutcomeChoice.Completed:
            {
                int? minutes = null;
                var typed = (form.Minutes ?? "").Trim();
                if (typed.Length > 0)
                {
                    if (!int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                        || parsed < MinMinutes || parsed > MaxMinutes)
                        errors.Add($"Actual minutes must be a whole number from {MinMinutes} to {MaxMinutes}.");
                    else
                        minutes = parsed;
                }

                return errors.Count > 0
                    ? new OutcomeValidation(null, false, errors)
                    : new OutcomeValidation(new StopOutcome(OutcomeStatus.Completed, null, minutes), false, errors);
            }

            case OutcomeChoice.Skipped:
            {
                var reason = PlainText.Clean(form.Reason, MaxReasonLength + 1);
                if (reason.Length == 0)
                    errors.Add("Say why the stop was skipped.");
                else if (reason.Length > MaxReasonLength)
                    errors.Add($"The reason can be at most {MaxReasonLength} characters.");

                return errors.Count > 0
                    ? new OutcomeValidation(null, false, errors)
                    : new OutcomeValidation(new StopOutcome(OutcomeStatus.Skipped, reason, null), false, errors);
            }

            default:
                errors.Add("Pick Completed, Skipped or Not done yet.");
                return new OutcomeValidation(null, false, errors);
        }
    }

    public static string Label(StopOutcome outcome) => outcome.Status switch
    {
        OutcomeStatus.Completed => outcome.ActualMinutes is { } m ? $"Completed ({m} min)" : "Completed",
        OutcomeStatus.Skipped => "Skipped: " + outcome.Reason,
        _ => "Planned again (skipped earlier: " + outcome.Reason + ")"
    };
}

public sealed record OutcomeSaveResult(bool Saved, IReadOnlyList<string> Errors);

public interface IOutcomeRepository
{
    /// <summary>The outcomes from <paramref name="from"/> to <paramref name="to"/> (both included), for each date by customer id. Days with none are missing.</summary>
    Task<IReadOnlyDictionary<DateOnly, IReadOnlyDictionary<int, StopOutcome>>> GetRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>For each date from <paramref name="from"/> to <paramref name="to"/>, how many planned stops are completed. Days with none are missing.</summary>
    Task<IReadOnlyDictionary<DateOnly, int>> GetCompletedCountsAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>
    /// Checks the form (see <see cref="OutcomeRules.Validate"/>) and that the customer really has a stop that day, then saves
    /// it. Nothing is changed when it is not valid.
    /// </summary>
    Task<OutcomeSaveResult> SetAsync(OutcomeForm form, CancellationToken ct = default);
}
