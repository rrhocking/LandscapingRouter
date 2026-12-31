using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandscapingRouter.Infrastructure;

public sealed class EfCrewMemberRepository(IDbContextFactory<RoutingDbContext> factory) : ICrewMemberRepository
{
    public async Task<bool> SetMemberAsync(DateOnly date, int employeeId, int? crewId, CancellationToken ct = default)
    {
        if (!MonthCalendar.IsCovered(date))
            return false;

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var existing = await db.CrewAssignments.FirstOrDefaultAsync(a => a.Date == date && a.EmployeeId == employeeId, ct);

        if (crewId is not { } crew)
        {
            // Taking someone off a crew only needs the person to exist (they may have become inactive since).
            if (!await db.Employees.AnyAsync(e => e.EmployeeId == employeeId, ct))
                return false;

            if (existing is not null)
            {
                db.CrewAssignments.Remove(existing);
                await db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
            return true;
        }

        // The same rules as the weekly grid: only active employees, only crews that exist, one crew per person per day.
        // The database says who and what exists, so a made-up id is refused.
        var employeeIds = (await db.Employees.Where(e => e.Active).Select(e => e.EmployeeId).ToListAsync(ct)).ToHashSet();
        var crewIds = (await db.Crews.Select(c => c.Id).ToListAsync(ct)).ToHashSet();
        var check = WeekRules.Validate(WeekRules.MondayOf(date), [new AssignmentEntry(date, employeeId, crew)], employeeIds, crewIds);
        if (!check.IsValid)
            return false;

        if (existing is null)
            db.CrewAssignments.Add(new CrewAssignment { Date = date, EmployeeId = employeeId, CrewId = crew });
        else
            existing.CrewId = crew;

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
