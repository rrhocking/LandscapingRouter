using LandscapingRouter.Application;
using LandscapingRouter.Domain;
using Microsoft.EntityFrameworkCore;

namespace LandscapingRouter.Infrastructure;

public sealed class EfStopMoveRepository(IDbContextFactory<RoutingDbContext> factory) : IStopMoveRepository
{
    public async Task<bool> MoveAsync(StopMove move, CancellationToken ct = default)
    {
        if (!StopMoveRules.IsValidDay(move.Date))
            return false;

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The database is the source of truth: the stop and the crew must really exist.
        var visit = await db.Visits.FirstOrDefaultAsync(v => v.Id == move.VisitId, ct);
        if (visit is null || !await db.Crews.AnyAsync(c => c.Id == move.CrewId, ct))
            return false;

        if (visit.Date == move.Date && visit.CrewId == move.CrewId)
            return false; // nothing to change

        // A customer is visited once a day, so a second stop for the same customer on that day is refused.
        if (await db.Visits.AnyAsync(v => v.Date == move.Date && v.CustomerId == visit.CustomerId && v.Id != visit.Id, ct))
            return false;

        var oldDate = visit.Date;
        var oldCrewId = visit.CrewId;
        var customerId = visit.CustomerId;

        // A completed stop is done and stays where it is. A skipped stop can go to another day.
        var outcome = await db.VisitOutcomes.FirstOrDefaultAsync(x => x.Date == oldDate && x.CustomerId == customerId, ct);
        if (outcome is not null && outcome.Status == nameof(OutcomeStatus.Completed))
            return false;

        var last = await db.Visits
            .Where(v => v.Date == move.Date && v.CrewId == move.CrewId && v.Id != visit.Id)
            .MaxAsync(v => (int?)v.Sequence, ct) ?? 0;

        visit.Date = move.Date;
        visit.CrewId = move.CrewId;
        visit.Sequence = last + 1;
        await db.SaveChangesAsync(ct);

        // Close the gap the stop left. Only this crew-day and the one it joined are re-numbered.
        await RenumberAsync(db, oldDate, oldCrewId, ct);

        if (oldDate != move.Date)
        {
            // Changes saved for the old day (a different time or note) belong to that day only.
            await db.SavedVisitEdits.Where(x => x.Date == oldDate && x.CustomerId == customerId).ExecuteDeleteAsync(ct);
            await db.HandPlacedStops.Where(x => x.Date == oldDate && x.CustomerId == customerId).ExecuteDeleteAsync(ct);

            // A skipped stop keeps its reason: on the new day it is planned again, with a note about the earlier skip.
            if (outcome is not null)
            {
                db.VisitOutcomes.Remove(outcome);
                db.VisitOutcomes.Add(new VisitOutcome
                {
                    Date = move.Date,
                    CustomerId = customerId,
                    Status = nameof(OutcomeStatus.Rescheduled),
                    Reason = outcome.Reason
                });
            }
        }

        await MarkHandPlacedAsync(db, move.Date, customerId, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<bool> NudgeAsync(StopNudge nudge, CancellationToken ct = default)
    {
        if (!StopMoveRules.IsValidDirection(nudge.Direction))
            return false;

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var visit = await db.Visits.FirstOrDefaultAsync(v => v.Id == nudge.VisitId, ct);
        if (visit is null)
            return false;

        var day = await db.Visits
            .Where(v => v.Date == visit.Date && v.CrewId == visit.CrewId)
            .OrderBy(v => v.Sequence).ThenBy(v => v.Id)
            .ToListAsync(ct);

        var index = day.FindIndex(v => v.Id == visit.Id);
        var other = index + nudge.Direction;
        if (other < 0 || other >= day.Count)
            return false;

        (day[index], day[other]) = (day[other], day[index]);
        for (var i = 0; i < day.Count; i++)
            day[i].Sequence = i + 1;

        await MarkHandPlacedAsync(db, visit.Date, visit.CustomerId, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<DayMoveResult> MoveDayAsync(DayMove move, CancellationToken ct = default)
    {
        if (!StopMoveRules.IsValidDay(move.From) || !StopMoveRules.IsValidDay(move.To))
            return new DayMoveResult(false, 0, "Stops can only move between work days (Monday to Saturday) on the calendar.");
        if (move.From == move.To)
            return new DayMoveResult(false, 0, "Pick a different day.");

        await using var db = await factory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The database decides what is on the day and what is already done.
        var visits = await db.Visits.Where(v => v.Date == move.From).OrderBy(v => v.CrewId).ThenBy(v => v.Sequence).ThenBy(v => v.Id).ToListAsync(ct);
        var outcomes = await db.VisitOutcomes.Where(x => x.Date == move.From).ToListAsync(ct);
        var done = outcomes.Where(x => x.Status == nameof(OutcomeStatus.Completed)).Select(x => x.CustomerId).ToHashSet();
        var open = visits.Where(v => !done.Contains(v.CustomerId)).ToList();
        if (open.Count == 0)
            return new DayMoveResult(false, 0, "There are no open stops to move on that day.");

        var customerIds = open.Select(v => v.CustomerId).ToList();
        if (await db.Visits.AnyAsync(v => v.Date == move.To && customerIds.Contains(v.CustomerId), ct))
            return new DayMoveResult(false, 0, "A customer already has a stop on the new day, so nothing was moved.");

        var lastByCrew = await db.Visits.Where(v => v.Date == move.To)
            .GroupBy(v => v.CrewId).Select(g => new { g.Key, Last = g.Max(v => v.Sequence) })
            .ToDictionaryAsync(x => x.Key, x => x.Last, ct);

        foreach (var visit in open)
        {
            var next = lastByCrew.GetValueOrDefault(visit.CrewId) + 1;
            lastByCrew[visit.CrewId] = next;
            visit.Date = move.To;
            visit.Sequence = next;
        }
        await db.SaveChangesAsync(ct);

        foreach (var crewId in open.Select(v => v.CrewId).Distinct())
            await RenumberAsync(db, move.From, crewId, ct);

        // Changes saved for the old day belong to that day only. Skipped stops are planned again on the new day.
        await db.SavedVisitEdits.Where(x => x.Date == move.From && customerIds.Contains(x.CustomerId)).ExecuteDeleteAsync(ct);
        await db.HandPlacedStops.Where(x => x.Date == move.From && customerIds.Contains(x.CustomerId)).ExecuteDeleteAsync(ct);

        foreach (var outcome in outcomes.Where(x => !done.Contains(x.CustomerId)))
        {
            db.VisitOutcomes.Remove(outcome);
            db.VisitOutcomes.Add(new VisitOutcome
            {
                Date = move.To,
                CustomerId = outcome.CustomerId,
                Status = nameof(OutcomeStatus.Rescheduled),
                Reason = outcome.Reason
            });
        }

        foreach (var customerId in customerIds)
            await MarkHandPlacedAsync(db, move.To, customerId, ct);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new DayMoveResult(true, open.Count, null);
    }

    private static async Task RenumberAsync(RoutingDbContext db, DateOnly date, int crewId, CancellationToken ct)
    {
        var rest = await db.Visits
            .Where(v => v.Date == date && v.CrewId == crewId)
            .OrderBy(v => v.Sequence).ThenBy(v => v.Id)
            .ToListAsync(ct);

        for (var i = 0; i < rest.Count; i++)
            rest[i].Sequence = i + 1;

        await db.SaveChangesAsync(ct);
    }

    private static async Task MarkHandPlacedAsync(RoutingDbContext db, DateOnly date, int customerId, CancellationToken ct)
    {
        if (!await db.HandPlacedStops.AnyAsync(x => x.Date == date && x.CustomerId == customerId, ct))
            db.HandPlacedStops.Add(new HandPlacedStop { Date = date, CustomerId = customerId });
    }
}
