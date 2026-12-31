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

    public async Task<IReadOnlyList<Visit>> GetForRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Visits
            .AsNoTracking()
            .Include(v => v.Customer)
            .Include(v => v.Crew)
            .Where(v => v.Date >= from && v.Date <= to)
            .OrderBy(v => v.Date).ThenBy(v => v.CrewId).ThenBy(v => v.Sequence)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<DateOnly, int>> GetCountsAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        // One grouped query for the whole range, instead of one query per day. Customer is not loaded: only counts leave the database.
        var rows = await db.Visits
            .AsNoTracking()
            .Where(v => v.Date >= from && v.Date <= to)
            .GroupBy(v => v.Date)
            .Select(g => new { Date = g.Key, Houses = g.Count() })
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.Date, r => r.Houses);
    }
}
