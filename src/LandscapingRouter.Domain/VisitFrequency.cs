namespace LandscapingRouter.Domain;

/// <summary>How often a customer is serviced. No contracts, so OneTime is a first-class value.</summary>
public enum VisitFrequency
{
    EveryOtherWeek,
    TwiceMonthly,
    Monthly,
    OneTime
}
