using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

public enum ProposalMode
{
    /// <summary>Fill only the days that have nothing planned yet. Days that are already planned are not changed.</summary>
    FillEmptyDays,

    /// <summary>Plan the days again, keeping the stops placed by hand where they are. Confirmed days are left alone.</summary>
    KeepMyChanges
}

/// <param name="Monday">The Monday of the week.</param>
/// <param name="Day">One day to plan on its own, or null for the whole week (Monday to Saturday).</param>
public sealed record ProposalRequest(DateOnly Monday, DateOnly? Day, ProposalMode Mode);

public sealed record ProposalResult(bool Success, string Message, IReadOnlyList<DateOnly> ChangedDays);

public interface IProposalWriter
{
    /// <summary>
    /// Replaces the stops of each proposed day with the proposal, and the crew members when the proposal has them, all or
    /// nothing in one transaction. The proposal is checked first (see <see cref="ProposalRules.Validate"/>) against
    /// who and what really exists in the database. Returns false and changes nothing when it is not valid.
    /// </summary>
    Task<bool> ApplyAsync(IReadOnlyList<DayProposal> days, CancellationToken ct = default);
}

/// <summary>Reads the week, asks the <see cref="ProposalEngine"/> what to suggest, and saves it through <see cref="IProposalWriter"/>.</summary>
public sealed class ProposalService(
    ProposalEngine engine,
    ICustomerRepository customers,
    ICrewRepository crews,
    IEmployeeRepository employees,
    IVisitRepository visits,
    IPlanStatusRepository status,
    IOutcomeRepository outcomes,
    IProposalWriter writer)
{
    public async Task<ProposalResult> ProposeAsync(ProposalRequest request, GeoPoint depot, CancellationToken ct = default)
    {
        var monday = request.Monday;
        if (monday.DayOfWeek != DayOfWeek.Monday || !MonthCalendar.IsCovered(monday))
            return Fail("That is not a week this planner can plan.");

        var saturday = monday.AddDays(MonthCalendar.DaysPerWeek - 1);
        if (request.Day is { } one && (one < monday || one > saturday))
            return Fail("That day is not in this week.");

        var requested = request.Day is { } single
            ? new List<DateOnly> { single }
            : Enumerable.Range(0, MonthCalendar.DaysPerWeek).Select(n => monday.AddDays(n)).ToList();

        var existing = await visits.GetForRangeAsync(monday, saturday, ct);
        var planned = existing.Select(v => v.Date).ToHashSet();
        var confirmed = await status.GetConfirmedAsync(monday, saturday, ct);
        var handPlaced = await status.GetHandPlacedAsync(monday, saturday, ct);
        var marked = await outcomes.GetRangeAsync(monday, saturday, ct);

        List<DateOnly> targets;
        var notes = new List<string>();
        if (request.Mode == ProposalMode.FillEmptyDays)
        {
            targets = requested.Where(day => !planned.Contains(day)).ToList();
            var alreadyPlanned = requested.Count - targets.Count;
            if (alreadyPlanned > 0)
                notes.Add(alreadyPlanned == 1
                    ? "A day that was already planned was left as it is. Use Re-propose to plan it again."
                    : $"{alreadyPlanned} days that were already planned were left as they are. Use Re-propose to plan them again.");
        }
        else
        {
            targets = requested.Where(day => !confirmed.Contains(day)).ToList();
            var left = requested.Count - targets.Count;
            if (left > 0)
                notes.Add(left == 1
                    ? "A confirmed day was left alone. Put it back to draft first to plan it again."
                    : $"{left} confirmed days were left alone. Put them back to draft first to plan them again.");
        }

        if (targets.Count == 0)
        {
            if (notes.Count == 0)
                notes.Add("Nothing to propose.");
            return new ProposalResult(false, string.Join(" ", notes), []);
        }

        // Stops that stay: every stop on a day that is not being proposed, and (when keeping my changes) the stops placed by
        // hand and the stops already marked completed or skipped, which are history and are never planned over.
        var kept = existing
            .Where(v => !targets.Contains(v.Date) || (request.Mode == ProposalMode.KeepMyChanges
                                                      && (IsPlacedByHand(handPlaced, v) || IsMarkedDoneOrSkipped(marked, v))))
            .Select(v => new KeptStop(v.Date, v.CustomerId, v.CrewId, v.Sequence))
            .ToList();

        var crewList = await crews.GetAllAsync(ct);
        var assignments = await crews.GetWeekAsync(monday, ct);
        var staffed = assignments.Select(a => a.Date).Where(targets.Contains).ToHashSet();

        var proposal = engine.Propose(
            targets, await customers.GetActiveAsync(ct), crewList, await employees.GetAllAsync(ct), depot, kept, staffed);

        if (!await writer.ApplyAsync(proposal, ct))
            return Fail("The proposal could not be saved. Reload the page and try again.");

        var houses = proposal.Sum(p => p.Visits.Count);
        var changed = proposal.Select(p => p.Date).ToList();
        var headline = houses == 0
            ? "Nothing is due on that day, so nothing was planned."
            : $"Proposed {(houses == 1 ? "1 house" : $"{houses} houses")} on {(changed.Count == 1 ? "1 day" : $"{changed.Count} days")}.";
        return new ProposalResult(true, string.Join(" ", new[] { headline }.Concat(notes)), changed);

        static ProposalResult Fail(string message) => new(false, message, []);

        static bool IsPlacedByHand(IReadOnlyDictionary<DateOnly, IReadOnlySet<int>> placed, Visit v) =>
            placed.TryGetValue(v.Date, out var ids) && ids.Contains(v.CustomerId);

        static bool IsMarkedDoneOrSkipped(IReadOnlyDictionary<DateOnly, IReadOnlyDictionary<int, StopOutcome>> marks, Visit v) =>
            marks.TryGetValue(v.Date, out var day) && day.TryGetValue(v.CustomerId, out var outcome)
            && outcome.Status is OutcomeStatus.Completed or OutcomeStatus.Skipped;
    }
}
