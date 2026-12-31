using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandscapingRouter.Infrastructure;

public sealed class EfProposalWriter(IDbContextFactory<RoutingDbContext> factory) : IProposalWriter
{
    public async Task<bool> ApplyAsync(IReadOnlyList<DayProposal> days, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The database is the source of truth for who and what exists, so a made-up id is refused here.
        var customerIds = (await db.Customers.Where(c => c.IsActive).Select(c => c.Id).ToListAsync(ct)).ToHashSet();
        var crewIds = (await db.Crews.Select(c => c.Id).ToListAsync(ct)).ToHashSet();
        var employeeIds = (await db.Employees.Where(e => e.Active).Select(e => e.EmployeeId).ToListAsync(ct)).ToHashSet();

        if (ProposalRules.Validate(days, customerIds, crewIds, employeeIds).Count > 0)
            return false;

        foreach (var day in days)
        {
            var date = day.Date;
            await db.Visits.Where(v => v.Date == date).ExecuteDeleteAsync(ct);
            db.Visits.AddRange(day.Visits.Select(v => new Visit
            {
                CustomerId = v.CustomerId,
                CrewId = v.CrewId,
                Date = date,
                Sequence = v.Sequence
            }));

            if (day.Members is { } members)
            {
                await db.CrewAssignments.Where(a => a.Date == date).ExecuteDeleteAsync(ct);
                db.CrewAssignments.AddRange(members.Select(m => new CrewAssignment { Date = date, EmployeeId = m.EmployeeId, CrewId = m.CrewId }));
            }
        }

        await db.SaveChangesAsync(ct);

        // Time and note changes, and by-hand markers, belong to a stop. A stop that is no longer on its day takes them with it.
        var dates = days.Select(d => d.Date).ToList();
        await db.SavedVisitEdits
            .Where(x => dates.Contains(x.Date) && !db.Visits.Any(v => v.Date == x.Date && v.CustomerId == x.CustomerId))
            .ExecuteDeleteAsync(ct);
        await db.HandPlacedStops
            .Where(x => dates.Contains(x.Date) && !db.Visits.Any(v => v.Date == x.Date && v.CustomerId == x.CustomerId))
            .ExecuteDeleteAsync(ct);
        await db.VisitOutcomes
            .Where(x => dates.Contains(x.Date) && !db.Visits.Any(v => v.Date == x.Date && v.CustomerId == x.CustomerId))
            .ExecuteDeleteAsync(ct);

        await transaction.CommitAsync(ct);
        return true;
    }
}
