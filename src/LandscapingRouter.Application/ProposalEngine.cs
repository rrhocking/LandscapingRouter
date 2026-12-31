using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>One proposed stop: which customer, on which crew, in which place in that crew's day (1 is first).</summary>
public sealed record ProposedVisit(int CustomerId, int CrewId, int Sequence);

/// <summary>One proposed crew member for a day.</summary>
public sealed record ProposedMember(int EmployeeId, int CrewId);

/// <summary>
/// The proposal for one day: its stops, and who is on each crew. <see cref="Members"/> is null when the day already has
/// people on its crews, which are then left as they are.
/// </summary>
public sealed record DayProposal(DateOnly Date, IReadOnlyList<ProposedVisit> Visits, IReadOnlyList<ProposedMember>? Members);

/// <summary>A stop that stays where it is while the rest is proposed: placed by hand, or on a day that is not being proposed.</summary>
public sealed record KeptStop(DateOnly Date, int CustomerId, int CrewId, int Sequence);

public static class ProposalRules
{
    /// <summary>A crew's day longer than this many minutes on site (9 hours) is flagged as a long day. It is a flag, never a block.</summary>
    public const int LongDayMinutes = 9 * 60;

    public const int MaxDays = MonthCalendar.DaysPerWeek;

    public static bool IsLongDay(int minutes) => minutes > LongDayMinutes;

    /// <summary>
    /// Checks a proposal before it is saved. Returns the problems found; an empty list means it is safe to save.
    /// The sets say who and what really exists, so a made-up id is refused.
    /// </summary>
    public static IReadOnlyList<string> Validate(
        IReadOnlyList<DayProposal> days,
        IReadOnlySet<int> activeCustomerIds,
        IReadOnlySet<int> crewIds,
        IReadOnlySet<int> activeEmployeeIds)
    {
        var errors = new List<string>();

        if (days.Count == 0 || days.Count > MaxDays)
            errors.Add("A proposal covers one to six days.");
        if (days.Select(d => d.Date).Distinct().Count() != days.Count)
            errors.Add("A day can be in a proposal only once.");
        if (days.Any(d => !StopMoveRules.IsValidDay(d.Date)))
            errors.Add("Every day must be Monday to Saturday inside the calendar years.");
        if (days.Select(d => WeekRules.MondayOf(d.Date)).Distinct().Count() > 1)
            errors.Add("A proposal must stay inside one week.");

        var allVisits = days.SelectMany(d => d.Visits).ToList();
        if (allVisits.Any(v => !activeCustomerIds.Contains(v.CustomerId)))
            errors.Add("A stop names a customer who does not exist or is not active.");
        if (allVisits.Any(v => !crewIds.Contains(v.CrewId)))
            errors.Add("A stop names a crew that does not exist.");
        if (allVisits.GroupBy(v => v.CustomerId).Any(g => g.Count() > 1))
            errors.Add("A customer can have only one stop in a proposal.");

        foreach (var day in days)
        {
            foreach (var crew in day.Visits.GroupBy(v => v.CrewId))
            {
                var numbers = crew.Select(v => v.Sequence).OrderBy(n => n).ToArray();
                if (!numbers.SequenceEqual(Enumerable.Range(1, numbers.Length)))
                    errors.Add("Stop numbers must run 1, 2, 3 ... for each crew on each day.");
            }

            if (day.Members is { } members)
            {
                if (members.Any(m => !activeEmployeeIds.Contains(m.EmployeeId)))
                    errors.Add("A crew member is not an active employee.");
                if (members.Any(m => !crewIds.Contains(m.CrewId)))
                    errors.Add("A crew member is on a crew that does not exist.");
                if (members.GroupBy(m => m.EmployeeId).Any(g => g.Count() > 1))
                    errors.Add("A person can be on only one crew each day.");
            }
        }

        return errors.Distinct().ToList();
    }
}

/// <summary>
/// Suggests who works on which crew on one day. Only active people who are available that weekday are used, each person
/// is on one crew at most, and no crew gets more people than its size. People go first to their usual crew; the rest fill
/// the crews with the most room. The same input always gives the same answer.
/// </summary>
public static class CrewStaffing
{
    public static IReadOnlyList<ProposedMember> Propose(DateOnly date, IReadOnlyList<CrewInfo> workingCrews, IReadOnlyList<Employee> employees)
    {
        var crews = workingCrews.OrderBy(c => c.Id).ToList();
        var counts = crews.ToDictionary(c => c.Id, _ => 0);
        var sizes = crews.ToDictionary(c => c.Id, c => c.Size);
        var members = new List<ProposedMember>();

        var available = employees
            .Where(e => e.Active && e.Availability.Any(a => a.Day == date.DayOfWeek))
            .OrderBy(e => e.EmployeeId)
            .ToList();

        var left = new List<Employee>();
        foreach (var person in available)
        {
            if (person.CrewId is { } usual && counts.ContainsKey(usual) && counts[usual] < sizes[usual])
            {
                counts[usual]++;
                members.Add(new ProposedMember(person.EmployeeId, usual));
            }
            else
            {
                left.Add(person);
            }
        }

        foreach (var person in left)
        {
            // The crew with the most room; the lowest id when they tie.
            var best = crews
                .Where(c => counts[c.Id] < sizes[c.Id])
                .OrderByDescending(c => sizes[c.Id] - counts[c.Id])
                .ThenBy(c => c.Id)
                .FirstOrDefault();
            if (best is null)
                break;

            counts[best.Id]++;
            members.Add(new ProposedMember(person.EmployeeId, best.Id));
        }

        return members.OrderBy(m => m.CrewId).ThenBy(m => m.EmployeeId).ToList();
    }
}

/// <summary>
/// Pure planning logic for Propose week and Propose this day: for each day, who is due, split by area between the crews
/// with about equal time on site, put in driving order, and who works on which crew. Stops that must stay where they are
/// (<paramref name="kept"/>) are placed first, at their crew and as close to their old place as possible, and their customers
/// are never proposed a second time that week. No database, clock or page code, so it is easy to unit test, and the same input always gives
/// the same answer.
/// </summary>
public sealed class ProposalEngine(IRouteSolver solver)
{
    public IReadOnlyList<DayProposal> Propose(
        IReadOnlyList<DateOnly> days,
        IReadOnlyList<Customer> customers,
        IReadOnlyList<CrewInfo> crews,
        IReadOnlyList<Employee> employees,
        GeoPoint depot,
        IReadOnlyList<KeptStop> kept,
        IReadOnlySet<DateOnly> staffedDays)
    {
        var orderedCrews = crews.OrderBy(c => c.Id).ToList();
        var keptCustomers = kept.Select(k => k.CustomerId).ToHashSet();
        var result = new List<DayProposal>();

        foreach (var day in days.OrderBy(d => d))
        {
            var due = customers
                .Where(c => c.IsActive && WeekPlanner.IsDue(c, day) && !keptCustomers.Contains(c.Id))
                .OrderBy(c => c.Id)
                .ToList();

            var groups = CrewSplitter.Split(due, orderedCrews.Count, depot, c => c.ServiceMinutes);
            var visits = new List<ProposedVisit>();

            for (var g = 0; g < orderedCrews.Count; g++)
            {
                var crewId = orderedCrews[g].Id;
                var ids = solver.Sequence(groups[g], depot).Select(c => c.Id).ToList();

                // Stops that stay go back at the place they had (or at the end if the crew has fewer stops now).
                foreach (var stay in kept.Where(k => k.Date == day && k.CrewId == crewId).OrderBy(k => k.Sequence).ThenBy(k => k.CustomerId))
                    ids.Insert(Math.Min(Math.Max(stay.Sequence - 1, 0), ids.Count), stay.CustomerId);

                for (var i = 0; i < ids.Count; i++)
                    visits.Add(new ProposedVisit(ids[i], crewId, i + 1));
            }

            IReadOnlyList<ProposedMember>? members = null;
            if (visits.Count > 0 && !staffedDays.Contains(day))
            {
                var working = orderedCrews.Where(c => visits.Any(v => v.CrewId == c.Id)).ToList();
                members = CrewStaffing.Propose(day, working, employees);
            }

            result.Add(new DayProposal(day, visits, members));
        }

        return result;
    }
}
