namespace LandscapingRouter.Domain;

/// <summary>
/// A day whose plan has been confirmed. A day with no row here is still a draft. Kept in its own table so the original
/// Visit table does not change (an existing Private database is never altered by the demo-only features).
/// </summary>
public class ConfirmedDay
{
    public DateOnly Date { get; set; }
}

/// <summary>
/// A stop the landscaper placed or moved by hand on one day, so the screen can mark it. Its own table, for the same
/// reason as <see cref="ConfirmedDay"/>.
/// </summary>
public class HandPlacedStop
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public int CustomerId { get; set; }
}
