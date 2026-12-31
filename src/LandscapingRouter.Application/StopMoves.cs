namespace LandscapingRouter.Application;

/// <summary>Asks for one stop to go to another day and/or crew. It goes to the end of that crew's stops for the day.</summary>
public sealed record StopMove(int VisitId, DateOnly Date, int CrewId);

/// <summary>Asks for one stop to change places with its neighbour: -1 is one earlier (up), +1 is one later (down).</summary>
public sealed record StopNudge(int VisitId, int Direction);

public static class StopMoveRules
{
    /// <summary>A stop can only go to a day work is planned: a date the calendar covers, Monday to Saturday.</summary>
    public static bool IsValidDay(DateOnly date) => MonthCalendar.IsCovered(date) && date.DayOfWeek != DayOfWeek.Sunday;

    public static bool IsValidDirection(int direction) => direction is -1 or 1;
}

public interface IStopMoveRepository
{
    /// <summary>
    /// Moves a stop to another day and/or crew, at the end of that crew's stops. Only the two affected crew-days are
    /// re-numbered. The stop is marked as placed by hand. Returns false and changes nothing when the stop, the crew or
    /// the day does not exist or is not allowed, when nothing would change, or when the customer already has a stop on that day.
    /// </summary>
    Task<bool> MoveAsync(StopMove move, CancellationToken ct = default);

    /// <summary>
    /// Swaps a stop with the one before or after it in its crew's day, and marks it as placed by hand. Returns false
    /// and changes nothing when there is no such stop or no neighbour in that direction.
    /// </summary>
    Task<bool> NudgeAsync(StopNudge nudge, CancellationToken ct = default);
}

/// <summary>Asks for one person to be put on a crew for one day (or taken off, when <paramref name="CrewId"/> is null).</summary>
public sealed record MemberChange(DateOnly Date, int EmployeeId, int? CrewId);
