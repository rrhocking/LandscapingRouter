using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandscapingRouter.Infrastructure;

// A short-lived DbContext per call, created from a factory. Blazor Server components live as long as the
// user's browser connection, so a single long-lived DbContext would go stale and can hit concurrency errors.
public sealed class EfCustomerRepository(IDbContextFactory<RoutingDbContext> factory) : ICustomerRepository
{
    public async Task<IReadOnlyList<Customer>> GetActiveAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Customers
            .AsNoTracking() // read-only query: skips change tracking, so it is faster
            .Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .ToListAsync(ct);
    }
}
