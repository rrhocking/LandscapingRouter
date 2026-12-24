namespace LandscapingRouter.Domain;

/// <summary>
/// Extra details for a crew, kept in their own table so the original Crew table does not change.
/// (An existing Private database is never altered by the demo-only crew features.)
/// </summary>
public class CrewProfile
{
    public int CrewId { get; set; }

    /// <summary>A key from the fixed colour list in the Application layer, never free text.</summary>
    public string Color { get; set; } = "green";

    public string? Notes { get; set; }
}

/// <summary>One employee working on one crew on one day. An employee has at most one row per day.</summary>
public class CrewAssignment
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public int EmployeeId { get; set; }
    public int CrewId { get; set; }
}
