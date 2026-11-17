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

public interface IRouteSolver
{
    /// <summary>Returns the stops in the order they should be visited, starting from <paramref name="start"/>.</summary>
    IReadOnlyList<Customer> Sequence(IReadOnlyList<Customer> stops, GeoPoint start);
}
