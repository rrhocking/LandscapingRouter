using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandscapingRouter.Infrastructure;

// A short-lived DbContext per call, like the other repositories.
public sealed class EfEmployeeRepository(IDbContextFactory<RoutingDbContext> factory) : IEmployeeRepository
{
    public async Task<IReadOnlyList<Employee>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var employees = await db.Employees
            .AsNoTracking()
            .Include(e => e.Crew)
            .Include(e => e.Availability)
            .OrderBy(e => e.LastName).ThenBy(e => e.FirstName)
            .ToListAsync(ct);

        // Sorted here rather than in the query, because the database orders TimeOnly values as text.
        foreach (var employee in employees)
            employee.Availability = employee.Availability
                .OrderBy(a => EmployeeRules.DayOrder(a.Day)).ThenBy(a => a.Start)
                .ToList();

        return employees;
    }

    public async Task<IReadOnlyList<Crew>> GetCrewsAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Crews.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);
    }

    public async Task<bool> UpdateAsync(int employeeId, EmployeeUpdate update, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var employee = await db.Employees.Include(e => e.Availability)
            .SingleOrDefaultAsync(e => e.EmployeeId == employeeId, ct);
        if (employee is null)
            return false;

        if (update.CrewId is { } crewId && !await db.Crews.AnyAsync(c => c.Id == crewId, ct))
            return false;

        employee.FirstName = update.FirstName;
        employee.LastName = update.LastName;
        employee.JobTitle = update.JobTitle;
        employee.Phone = update.Phone;
        employee.Email = update.Email;
        employee.HireDate = update.HireDate;
        employee.Active = update.Active;
        employee.Notes = update.Notes;
        employee.CrewId = update.CrewId;

        // The old windows are replaced by the new ones in one save, so a person is never left half-updated.
        db.EmployeeAvailabilities.RemoveRange(employee.Availability);
        foreach (var window in update.Windows)
        {
            db.EmployeeAvailabilities.Add(new EmployeeAvailability
            {
                EmployeeId = employeeId,
                Day = window.Day,
                Start = window.Start,
                End = window.End
            });
        }

        await db.SaveChangesAsync(ct);

        // Someone who is no longer active drops off every crew's schedule. Their saved crew days are cleared, not
        // hidden, so making them active again later starts them with a clean schedule.
        if (!update.Active)
            await db.CrewAssignments.Where(a => a.EmployeeId == employeeId).ExecuteDeleteAsync(ct);

        await transaction.CommitAsync(ct);
        return true;
    }
}
