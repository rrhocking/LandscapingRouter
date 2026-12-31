using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandscapingRouter.Infrastructure;

// A short-lived DbContext per call. Changes that touch several tables run in one transaction, so a failure part-way
// leaves nothing half done.
public sealed class EfCrewRepository(IDbContextFactory<RoutingDbContext> factory) : ICrewRepository
{
    public async Task<IReadOnlyList<CrewInfo>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var crews = await db.Crews.AsNoTracking().OrderBy(c => c.Id).ToListAsync(ct);
        var profiles = await db.CrewProfiles.AsNoTracking().ToDictionaryAsync(p => p.CrewId, ct);

        return crews
            .Select(c => profiles.TryGetValue(c.Id, out var p)
                ? new CrewInfo(c.Id, c.Name, c.Size, CrewColors.Normalize(p.Color), p.Notes)
                : new CrewInfo(c.Id, c.Name, c.Size, CrewColors.Default, null))
            .ToList();
    }

    public async Task<int?> AddAsync(CrewUpdate update, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The limit is checked here, on the server, in the same transaction as the insert.
        if (await db.Crews.CountAsync(ct) >= CrewRules.MaxCrews)
            return null;

        var crew = new Crew { Name = update.Name, Size = update.Size };
        db.Crews.Add(crew);
        await db.SaveChangesAsync(ct); // the database assigns the id the profile needs

        db.CrewProfiles.Add(new CrewProfile { CrewId = crew.Id, Color = update.Color, Notes = update.Notes });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return crew.Id;
    }

    public async Task<bool> UpdateAsync(int crewId, CrewUpdate update, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var crew = await db.Crews.FirstOrDefaultAsync(c => c.Id == crewId, ct);
        if (crew is null)
            return false;

        crew.Name = update.Name;
        crew.Size = update.Size;

        var profile = await db.CrewProfiles.FirstOrDefaultAsync(p => p.CrewId == crewId, ct);
        if (profile is null)
            db.CrewProfiles.Add(new CrewProfile { CrewId = crewId, Color = update.Color, Notes = update.Notes });
        else
        {
            profile.Color = update.Color;
            profile.Notes = update.Notes;
        }

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<CrewDeleteResult> DeleteAsync(int crewId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var crew = await db.Crews.FirstOrDefaultAsync(c => c.Id == crewId, ct);
        if (crew is null)
            return CrewDeleteResult.NotFound;

        var heir = await db.Crews.Where(c => c.Id != crewId).OrderBy(c => c.Id).Select(c => (int?)c.Id).FirstOrDefaultAsync(ct);
        if (heir is null)
            return CrewDeleteResult.LastCrew;

        // Visits must always belong to a crew, so they go to the oldest remaining one before this crew is removed.
        // On a day when both crews had stops, the moved stops are added after the heir's own, in their old order, so
        // the day's stop numbers stay 1, 2, 3 ... without repeats.
        var moving = await db.Visits.Where(v => v.CrewId == crewId).OrderBy(v => v.Date).ThenBy(v => v.Sequence).ToListAsync(ct);
        var heirLast = (await db.Visits.Where(v => v.CrewId == heir.Value).Select(v => new { v.Date, v.Sequence }).ToListAsync(ct))
            .GroupBy(v => v.Date)
            .ToDictionary(g => g.Key, g => g.Max(v => v.Sequence));

        foreach (var day in moving.GroupBy(v => v.Date))
        {
            var last = heirLast.GetValueOrDefault(day.Key);
            foreach (var visit in day)
            {
                visit.CrewId = heir.Value;
                visit.Sequence = ++last;
            }
        }

        await db.SaveChangesAsync(ct);
        await db.Employees.Where(e => e.CrewId == crewId).ExecuteUpdateAsync(s => s.SetProperty(e => e.CrewId, (int?)null), ct);
        await db.CrewAssignments.Where(a => a.CrewId == crewId).ExecuteDeleteAsync(ct);
        await db.CrewProfiles.Where(p => p.CrewId == crewId).ExecuteDeleteAsync(ct);
        await db.Crews.Where(c => c.Id == crewId).ExecuteDeleteAsync(ct);

        await transaction.CommitAsync(ct);
        return CrewDeleteResult.Deleted;
    }

    public async Task<IReadOnlyList<AssignmentEntry>> GetWeekAsync(DateOnly weekStart, CancellationToken ct = default)
    {
        var weekEnd = weekStart.AddDays(6);
        await using var db = await factory.CreateDbContextAsync(ct);
        var rows = await db.CrewAssignments.AsNoTracking()
            .Where(a => a.Date >= weekStart && a.Date <= weekEnd)
            .ToListAsync(ct);

        return rows
            .OrderBy(a => a.Date).ThenBy(a => a.CrewId).ThenBy(a => a.EmployeeId)
            .Select(a => new AssignmentEntry(a.Date, a.EmployeeId, a.CrewId))
            .ToList();
    }

    public async Task<bool> SaveWeekAsync(DateOnly weekStart, IReadOnlyList<AssignmentEntry> entries, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The database is the source of truth for who and what exists, so a made-up id is refused here too.
        // Only active employees can be put on a crew.
        var employeeIds = (await db.Employees.Where(e => e.Active).Select(e => e.EmployeeId).ToListAsync(ct)).ToHashSet();
        var crewIds = (await db.Crews.Select(c => c.Id).ToListAsync(ct)).ToHashSet();

        var checkedEntries = WeekRules.Validate(weekStart, entries, employeeIds, crewIds);
        if (!checkedEntries.IsValid)
            return false;

        var weekEnd = weekStart.AddDays(6);
        await db.CrewAssignments.Where(a => a.Date >= weekStart && a.Date <= weekEnd).ExecuteDeleteAsync(ct);

        db.CrewAssignments.AddRange(checkedEntries.Entries!
            .Select(e => new CrewAssignment { Date = e.Date, EmployeeId = e.EmployeeId, CrewId = e.CrewId }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
