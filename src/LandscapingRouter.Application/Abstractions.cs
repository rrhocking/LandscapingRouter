using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

// Interfaces the rest of the app depends on. Infrastructure implements them.
// This is dependency inversion: the core never references EF Core or any database.

public interface ICustomerRepository
{
    Task<IReadOnlyList<Customer>> GetActiveAsync(CancellationToken ct = default);

    /// <summary>
    /// Saves already-validated values over an existing active customer. Returns false when there is no such customer.
    /// Only the time, how often and the day that goes with it can change here.
    /// </summary>
    Task<bool> UpdateAsync(int customerId, CustomerUpdate update, CancellationToken ct = default);
}

public interface IVisitRepository
{
    Task<IReadOnlyList<Visit>> GetForDateAsync(DateOnly date, CancellationToken ct = default);

    /// <summary>Every visit from <paramref name="from"/> to <paramref name="to"/>, both included, with its customer and crew, by date, crew and stop order.</summary>
    Task<IReadOnlyList<Visit>> GetForRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>
    /// How many houses are planned on each date from <paramref name="from"/> to <paramref name="to"/>, both included.
    /// A date with no houses is not in the result. One database query covers the whole range, and each number is the
    /// same count the Day plan page shows for that date.
    /// </summary>
    Task<IReadOnlyDictionary<DateOnly, int>> GetCountsAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
}

public interface ISavedEditRepository
{
    /// <summary>The saved time and note changes for one day, in customer id order.</summary>
    Task<IReadOnlyList<SavedEdit>> GetAsync(DateOnly date, CancellationToken ct = default);

    /// <summary>The saved changes for every day from <paramref name="from"/> to <paramref name="to"/>, both included. Days with none are missing.</summary>
    Task<IReadOnlyDictionary<DateOnly, IReadOnlyList<SavedEdit>>> GetRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>
    /// Replaces everything saved for one day with <paramref name="edits"/> (an empty list removes it). The edits are
    /// checked against the stops that really exist on that date; returns false and changes nothing when anything is invalid.
    /// </summary>
    Task<bool> ReplaceAsync(DateOnly date, IReadOnlyList<SavedEdit> edits, CancellationToken ct = default);
}

public interface IPlanStatusRepository
{
    /// <summary>The dates from <paramref name="from"/> to <paramref name="to"/> (both included) whose plan is confirmed.</summary>
    Task<IReadOnlySet<DateOnly>> GetConfirmedAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>
    /// Confirms (or puts back to draft) every date in the list, all or none. Returns false and changes nothing when
    /// the list is not valid (see <see cref="PlanStatuses.AreValidDates"/>) or when confirming a date that has no houses planned.
    /// </summary>
    Task<bool> SetConfirmedAsync(IReadOnlyList<DateOnly> dates, bool confirmed, CancellationToken ct = default);

    /// <summary>For each date from <paramref name="from"/> to <paramref name="to"/>, the customers whose stop was placed or moved by hand. Days with none are missing.</summary>
    Task<IReadOnlyDictionary<DateOnly, IReadOnlySet<int>>> GetHandPlacedAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
}

public interface ICrewMemberRepository
{
    /// <summary>
    /// Puts one person on a crew for one day, or takes them off every crew that day when <paramref name="crewId"/> is null.
    /// A person is on only one crew each day, so adding someone who is already on another crew moves them. This is the same
    /// data as the weekly grid on the Crews tab. Returns false and changes nothing when the day, person or crew is not valid
    /// (only active employees can be added).
    /// </summary>
    Task<bool> SetMemberAsync(DateOnly date, int employeeId, int? crewId, CancellationToken ct = default);
}

public interface IEmployeeRepository
{
    /// <summary>Every employee with their crew and availability, in name order.</summary>
    Task<IReadOnlyList<Employee>> GetAllAsync(CancellationToken ct = default);

    Task<IReadOnlyList<Crew>> GetCrewsAsync(CancellationToken ct = default);

    /// <summary>
    /// Saves already-validated values over an existing employee, replacing their availability windows. Returns false
    /// when there is no such employee (or crew). Employees cannot be added or deleted here.
    /// </summary>
    Task<bool> UpdateAsync(int employeeId, EmployeeUpdate update, CancellationToken ct = default);
}

public enum CrewDeleteResult { Deleted, NotFound, LastCrew }

public interface ICrewRepository
{
    /// <summary>Every crew with its color and notes, oldest first.</summary>
    Task<IReadOnlyList<CrewInfo>> GetAllAsync(CancellationToken ct = default);

    /// <summary>Adds a crew and returns its id, or null when there are already <see cref="CrewRules.MaxCrews"/>.</summary>
    Task<int?> AddAsync(CrewUpdate update, CancellationToken ct = default);

    /// <summary>Returns false when there is no such crew.</summary>
    Task<bool> UpdateAsync(int crewId, CrewUpdate update, CancellationToken ct = default);

    /// <summary>
    /// Deletes a crew. Its planned visits move to the oldest remaining crew, its people lose it as their usual crew,
    /// and its day assignments are removed. The last crew cannot be deleted.
    /// </summary>
    Task<CrewDeleteResult> DeleteAsync(int crewId, CancellationToken ct = default);

    /// <summary>Everyone's crew for each day of the week that starts on <paramref name="weekStart"/> (a Monday).</summary>
    Task<IReadOnlyList<AssignmentEntry>> GetWeekAsync(DateOnly weekStart, CancellationToken ct = default);

    /// <summary>Replaces the whole week's assignments. Returns false (and changes nothing) when anything is invalid.</summary>
    Task<bool> SaveWeekAsync(DateOnly weekStart, IReadOnlyList<AssignmentEntry> entries, CancellationToken ct = default);
}

public interface IRouteSolver
{
    /// <summary>Returns the stops in the order they should be visited, starting from <paramref name="start"/>.</summary>
    IReadOnlyList<Customer> Sequence(IReadOnlyList<Customer> stops, GeoPoint start);
}

public interface IRoadRouter
{
    /// <summary>
    /// Works out the road route through the waypoints in order (the depot, each stop, then the depot again).
    /// Returns null when there is no answer: routing is switched off, the service failed or is out of quota,
    /// or the request was not valid. Callers then fall back to straight lines, so the page always works.
    /// Throws <see cref="OperationCanceledException"/> only when the caller cancels.
    /// </summary>
    Task<RoadRoute?> GetRouteAsync(IReadOnlyList<GeoPoint> waypoints, CancellationToken ct = default);

    /// <summary>
    /// The written steps of the same route in Spanish, one list per leg. Only asked for when someone chooses Spanish,
    /// because it is a second request to the routing service. Null when there is no answer (routing off, failure, or
    /// the answer does not match the route). Routers that cannot do this keep the default, which is "no answer".
    /// </summary>
    Task<IReadOnlyList<IReadOnlyList<RoadStep>>?> GetSpanishStepsAsync(IReadOnlyList<GeoPoint> waypoints, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<IReadOnlyList<RoadStep>>?>(null);
}
