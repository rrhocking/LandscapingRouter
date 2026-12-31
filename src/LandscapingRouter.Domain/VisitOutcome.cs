namespace LandscapingRouter.Domain;

/// <summary>What happened at one customer's stop on one day. Its own table, so the original Visit table does not change.</summary>
public class VisitOutcome
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public int CustomerId { get; set; }

    /// <summary>One of "Completed", "Skipped" or "Rescheduled" (skipped on an earlier day, planned again on this one).</summary>
    public string Status { get; set; } = "";

    /// <summary>Why a stop was skipped (kept when it is moved to another day). Plain text.</summary>
    public string? Reason { get; set; }

    /// <summary>The minutes really spent, for a completed stop. Null when not recorded.</summary>
    public int? ActualMinutes { get; set; }
}
