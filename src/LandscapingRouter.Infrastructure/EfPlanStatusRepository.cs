using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandscapingRouter.Infrastructure;

public sealed class EfPlanStatusRepository(IDbContextFactory<RoutingDbContext> factory) : IPlanStatusRepository
{
    public async Task<IReadOnlySet<DateOnly>> GetConfirmedAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var dates = await db.ConfirmedDays
            .AsNoTracking()
            .Where(x => x.Date >= from && x.Date <= to)
            .Select(x => x.Date)
            .ToListAsync(ct);
        return dates.ToHashSet();
    }

    public async Task<bool> SetConfirmedAsync(IReadOnlyList<DateOnly> dates, bool confirmed, CancellationToken ct = default)
    {
        if (!PlanStatuses.AreValidDates(dates))
            return false;

        var wanted = dates.ToList();
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        if (confirmed)
        {
            // The database says which days really have houses planned, so an empty or made-up day cannot be confirmed.
            var planned = (await db.Visits.Where(v => wanted.Contains(v.Date)).Select(v => v.Date).Distinct().ToListAsync(ct)).ToHashSet();
            if (dates.Any(d => !planned.Contains(d)))
                return false;
        }

        await db.ConfirmedDays.Where(x => wanted.Contains(x.Date)).ExecuteDeleteAsync(ct);
        if (confirmed)
        {
            db.ConfirmedDays.AddRange(dates.Select(d => new ConfirmedDay { Date = d }));
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<IReadOnlyDictionary<DateOnly, IReadOnlySet<int>>> GetHandPlacedAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await db.HandPlacedStops
            .AsNoTracking()
            .Where(x => x.Date >= from && x.Date <= to)
            .Select(x => new { x.Date, x.CustomerId })
            .ToListAsync(ct);

        return rows
            .GroupBy(x => x.Date)
            .ToDictionary(g => g.Key, g => (IReadOnlySet<int>)g.Select(x => x.CustomerId).ToHashSet());
    }
}
