using LandscapingRouter.Domain;

namespace LandscapingRouter.Infrastructure;

/// <summary>
/// The real public places used as the demo's sample customers: libraries, public schools, parks and
/// civic buildings in Roswell, Alpharetta and Milton, Georgia. No private homes or businesses.
///
/// Sources:
/// - Coordinates: USGS Geographic Names Information System (GNIS), read through topoquest.com.
///   Alpharetta Branch Library and Cambridge High School come from latlong.net instead.
/// - Street addresses: fultoncountyga.gov (library) and miltonga.gov (schools). Where no street address
///   was checked, the address is just the city.
/// Locations are approximate (a point on or near the site, not a surveyed entrance), which is fine for a demo.
///
/// The order is deliberate: the seeder hands out visit frequencies by position, so mixing the kinds
/// keeps every frequency group varied.
/// </summary>
internal static class DemoPlaces
{
    internal sealed record Place(string Name, PlaceKind Kind, string Address, double Latitude, double Longitude);

    internal static readonly IReadOnlyList<Place> All =
    [
        new("Roswell City Hall", PlaceKind.CivicBuilding, "Roswell, GA", 34.02232, -84.35993),
        new("Alpharetta High School", PlaceKind.School, "Alpharetta, GA", 34.07565, -84.25538),
        new("Wills Park", PlaceKind.Park, "Alpharetta, GA", 34.07121, -84.30381),
        new("Roswell Branch Library", PlaceKind.Library, "Roswell, GA", 34.02510, -84.36048),
        new("Milton High School", PlaceKind.School, "13025 Birmingham Highway, Milton, GA 30004", 34.09932, -84.33645),
        new("Providence Park", PlaceKind.Park, "Milton, GA", 34.10843, -84.30020),
        new("Alpharetta City Hall", PlaceKind.CivicBuilding, "Alpharetta, GA", 34.07510, -84.29409),
        new("Hopewell Middle School", PlaceKind.School, "13060 Cogburn Road, Alpharetta, GA 30004", 34.10089, -84.28104),
        new("Roswell Historic District", PlaceKind.Landmark, "Roswell, GA", 34.01343, -84.36493),
        new("Alpharetta Branch Library", PlaceKind.Library, "10 Park Plaza, Alpharetta, GA 30009", 34.07388, -84.29226),
        new("Hembree Springs Elementary School", PlaceKind.School, "Roswell, GA", 34.05992, -84.33700),
        new("Waller Park", PlaceKind.Park, "Roswell, GA", 34.02093, -84.34881),
        new("Roswell Cultural Arts Center", PlaceKind.CivicBuilding, "Roswell, GA", 34.02343, -84.35770),
        new("Northwestern Middle School", PlaceKind.School, "12805 Birmingham Highway, Milton, GA 30004", 34.09594, -84.33734),
        new("Alpharetta City Park", PlaceKind.Park, "Alpharetta, GA", 34.07204, -84.30409),
        new("Roswell North Elementary School", PlaceKind.School, "Roswell, GA", 34.03804, -84.36907),
        new("Providence Outdoor Recreation Center", PlaceKind.CivicBuilding, "Milton, GA", 34.10870, -84.30150),
        new("Cambridge High School", PlaceKind.School, "2845 Bethany Bend, Milton, GA 30004", 34.11684, -84.27437),
        new("Alpharetta Community Development Center", PlaceKind.CivicBuilding, "Alpharetta, GA", 34.06840, -84.30170),
        new("Elkins Pointe Middle School", PlaceKind.School, "Roswell, GA", 34.05805, -84.33659),
        new("Alpharetta North Park", PlaceKind.Park, "Alpharetta, GA", 34.11010, -84.28187),
        new("Crabapple Crossing Elementary School", PlaceKind.School, "Milton, GA", 34.09291, -84.33790),
        new("Roswell Fire Station 1", PlaceKind.CivicBuilding, "Roswell, GA", 34.02611, -84.36037),
        new("Cogburn Woods Elementary School", PlaceKind.School, "Milton, GA", 34.10460, -84.28310),
        new("Alpharetta Fire Station 1", PlaceKind.CivicBuilding, "Alpharetta, GA", 34.07598, -84.27385),
        new("Mimosa Elementary School", PlaceKind.School, "Roswell, GA", 34.03627, -84.33194),
        new("Alpharetta Elementary School", PlaceKind.School, "Alpharetta, GA", 34.08152, -84.30142),
        new("Milton Fire Station 41", PlaceKind.CivicBuilding, "Milton, GA", 34.09105, -84.36178),
        new("Amana Academy", PlaceKind.School, "Alpharetta, GA", 34.06936, -84.30232),
        new("Alpharetta Police Department", PlaceKind.CivicBuilding, "Alpharetta, GA", 34.06848, -84.28413)
    ];
}
