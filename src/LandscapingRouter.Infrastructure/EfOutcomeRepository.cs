using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandscapingRouter.Infrastructure;

public sealed class EfOutcomeRepository(IDbContextFactory<RoutingDbContext> factory) : IOutcomeRepository
{
    public async Task<IReadOnlyDictionary<DateOnly, IReadOnlyDictionary<int, StopOutcome>>> GetRangeAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await db.VisitOutcomes
            .AsNoTracking()
            .Where(x => x.Date >= from && x.Date <= to)
            .ToListAsync(ct);

        return rows
            .GroupBy(x => x.Date)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyDictionary<int, StopOutcome>)g.ToDictionary(x => x.CustomerId, ToOutcome));
    }

    public async Task<IReadOnlyDictionary<DateOnly, int>> GetCompletedCountsAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var completed = nameof(OutcomeStatus.Completed);

        // Only stops that are really planned that day count, so an outcome left behind by a changed plan never adds to the total.
        var rows = await db.VisitOutcomes
            .AsNoTracking()
            .Where(x => x.Date >= from && x.Date <= to && x.Status == completed
                        && db.Visits.Any(v => v.Date == x.Date && v.CustomerId == x.CustomerId))
            .Select(x => x.Date)
            .ToListAsync(ct);

        return rows.GroupBy(d => d).ToDictionary(g => g.Key, g => g.Count());
    }

    public async Task<OutcomeSaveResult> SetAsync(OutcomeForm form, CancellationToken ct = default)
    {
        var check = OutcomeRules.Validate(form);
        if (!check.IsValid)
            return new OutcomeSaveResult(false, check.Errors);

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The database is the source of truth for which stops exist, so a made-up customer or day is refused.
        if (!await db.Visits.AnyAsync(v => v.Date == form.Date && v.CustomerId == form.CustomerId, ct))
            return new OutcomeSaveResult(false, ["That customer has no stop on that day."]);

        var existing = await db.VisitOutcomes.FirstOrDefaultAsync(x => x.Date == form.Date && x.CustomerId == form.CustomerId, ct);

        if (check.Clear)
        {
            // A stop planned again after a skip keeps its note about the earlier skip. Only done or skipped marks are cleared.
            if (existing is not null && existing.Status != nameof(OutcomeStatus.Rescheduled))
            {
                db.VisitOutcomes.Remove(existing);
                await db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
            return new OutcomeSaveResult(true, []);
        }

        var outcome = check.Outcome!;
        if (existing is null)
        {
            existing = new VisitOutcome { Date = form.Date, CustomerId = form.CustomerId };
            db.VisitOutcomes.Add(existing);
        }

        existing.Status = outcome.Status.ToString();
        existing.Reason = outcome.Reason;
        existing.ActualMinutes = outcome.ActualMinutes;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new OutcomeSaveResult(true, []);
    }

    private static StopOutcome ToOutcome(VisitOutcome row) =>
        new(Enum.TryParse<OutcomeStatus>(row.Status, out var status) ? status : OutcomeStatus.Completed, row.Reason, row.ActualMinutes);
}
