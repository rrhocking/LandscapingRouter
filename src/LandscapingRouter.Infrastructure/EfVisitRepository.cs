using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandscapingRouter.Infrastructure;

public sealed class EfVisitRepository(IDbContextFactory<RoutingDbContext> factory) : IVisitRepository
{
    public async Task<IReadOnlyList<Visit>> GetForDateAsync(DateOnly date, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Visits
            .AsNoTracking()
            .Include(v => v.Customer) // eager-load, to avoid one extra query per row (the "N+1" problem)
            .Include(v => v.Crew)
            .Where(v => v.Date == date)
            .OrderBy(v => v.CrewId).ThenBy(v => v.Sequence)
            .ToListAsync(ct);
    }
}
