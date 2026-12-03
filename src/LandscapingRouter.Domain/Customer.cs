namespace LandscapingRouter.Domain;

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }

    /// <summary>What kind of place this is (library, school, park...). Null when not recorded, as for most real customers.</summary>
    public PlaceKind? Kind { get; set; }

    public VisitFrequency Frequency { get; set; }

    /// <summary>Usual weekday for repeat customers. Null for one-time jobs.</summary>
    public DayOfWeek? PreferredDay { get; set; }

    /// <summary>The single service date for OneTime customers.</summary>
    public DateOnly? OneTimeDate { get; set; }

    public int ServiceMinutes { get; set; } = 30;
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;

    // Read-only, so EF Core does not map it to a column.
    public GeoPoint Location => new(Latitude, Longitude);
}
