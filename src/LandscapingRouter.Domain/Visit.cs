namespace LandscapingRouter.Domain;

public enum VisitStatus
{
    Scheduled,
    Completed,
    Skipped
}

/// <summary>One planned stop: a customer, on a date, in a position within that day's route.</summary>
public class Visit
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int CrewId { get; set; }
    public Crew? Crew { get; set; }
    public DateOnly Date { get; set; }

    /// <summary>1-based position in the day's route.</summary>
    public int Sequence { get; set; }

    public VisitStatus Status { get; set; } = VisitStatus.Scheduled;
}
