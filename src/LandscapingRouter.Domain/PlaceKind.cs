namespace LandscapingRouter.Domain;

/// <summary>
/// What kind of place a customer site is. Shown on the Customers page today, and a natural input
/// for other features later.
/// </summary>
public enum PlaceKind
{
    Library,
    School,
    Park,
    CivicBuilding,
    Landmark
}
