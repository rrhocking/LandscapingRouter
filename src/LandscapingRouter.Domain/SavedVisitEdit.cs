namespace LandscapingRouter.Domain;

/// <summary>
/// A changed time and/or note for one customer's stop on one day, saved from the Day plan page. It lives in its own
/// table so the original Visit and Customer tables do not change (an existing Private database is never altered by
/// the demo-only features). A null field means "not changed"; a note of "" means it was cleared on purpose.
/// </summary>
public class SavedVisitEdit
{
    public int Id { get; set; }
    public DateOnly Date { get; set; }
    public int CustomerId { get; set; }
    public int? Minutes { get; set; }
    public string? Notes { get; set; }
}
