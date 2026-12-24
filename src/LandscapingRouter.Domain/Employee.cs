namespace LandscapingRouter.Domain;

/// <summary>A person who works for the landscaping company. No pay or other money fields, on purpose.</summary>
public class Employee
{
    public int EmployeeId { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string JobTitle { get; set; } = JobTitles.Laborer;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public DateOnly HireDate { get; set; }
    public bool Active { get; set; } = true;
    public string? Notes { get; set; }

    /// <summary>The crew this person works on, if any.</summary>
    public int? CrewId { get; set; }
    public Crew? Crew { get; set; }

    /// <summary>When the person can work: one row per window, so a day can have several and a day can be left out.</summary>
    public List<EmployeeAvailability> Availability { get; set; } = [];

    public string FullName => $"{FirstName} {LastName}";
}

/// <summary>One window of time on one weekday, such as Monday from 7:00 to 15:30.</summary>
public class EmployeeAvailability
{
    public int Id { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
    public DayOfWeek Day { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
}

/// <summary>The job titles to pick from. A fixed list keeps the field tidy and gives typed text nowhere to go.</summary>
public static class JobTitles
{
    public const string CrewLead = "Crew lead";
    public const string MowerOperator = "Mower operator";
    public const string Laborer = "Laborer";
    public const string IrrigationTech = "Irrigation tech";

    public static readonly IReadOnlyList<string> All = [CrewLead, MowerOperator, Laborer, IrrigationTech];
}
