using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

// Interfaces the rest of the app depends on. Infrastructure implements them.
// This is dependency inversion: the core never references EF Core or any database.

public interface ICustomerRepository
{
    Task<IReadOnlyList<Customer>> GetActiveAsync(CancellationToken ct = default);
}

public interface IVisitRepository
{
    Task<IReadOnlyList<Visit>> GetForDateAsync(DateOnly date, CancellationToken ct = default);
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
}
