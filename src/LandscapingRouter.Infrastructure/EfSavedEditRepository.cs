using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandscapingRouter.Infrastructure;

public sealed class EfSavedEditRepository(IDbContextFactory<RoutingDbContext> factory) : ISavedEditRepository
{
    public async Task<IReadOnlyList<SavedEdit>> GetAsync(DateOnly date, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.SavedVisitEdits
            .AsNoTracking()
            .Where(x => x.Date == date)
            .OrderBy(x => x.CustomerId)
            .Select(x => new SavedEdit(x.CustomerId, x.Minutes, x.Notes))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<DateOnly, IReadOnlyList<SavedEdit>>> GetRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await db.SavedVisitEdits
            .AsNoTracking()
            .Where(x => x.Date >= from && x.Date <= to)
            .OrderBy(x => x.Date).ThenBy(x => x.CustomerId)
            .ToListAsync(ct);

        return rows
            .GroupBy(x => x.Date)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<SavedEdit>)g.Select(x => new SavedEdit(x.CustomerId, x.Minutes, x.Notes)).ToList());
    }

    public async Task<bool> ReplaceAsync(DateOnly date, IReadOnlyList<SavedEdit> edits, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The database is the source of truth for which customers have a stop that day, so a made-up id is refused here.
        var onDay = (await db.Visits.Where(v => v.Date == date).Select(v => v.CustomerId).ToListAsync(ct)).ToHashSet();

        var checkedEdits = DayEditRules.Validate(date, edits, onDay);
        if (!checkedEdits.IsValid)
            return false;

        await db.SavedVisitEdits.Where(x => x.Date == date).ExecuteDeleteAsync(ct);

        db.SavedVisitEdits.AddRange(checkedEdits.Edits!.Select(e => new SavedVisitEdit
        {
            Date = date,
            CustomerId = e.CustomerId,
            Minutes = e.Minutes,
            Notes = e.Notes
        }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
