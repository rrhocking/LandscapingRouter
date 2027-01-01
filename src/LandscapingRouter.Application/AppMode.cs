using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>
/// Demo = fake data, safe to show publicly. Private = real customers.
/// Private is the default on purpose: fake data must be explicitly requested.
/// </summary>
public enum AppMode
{
    Private,
    Demo
}

public sealed class AppOptions
{
    public AppMode Mode { get; init; } = AppMode.Private;

    /// <summary>Where the crew's day starts and ends (the shop). Configurable through App:DepotLatitude / App:DepotLongitude.</summary>
    public GeoPoint Depot { get; init; } = new(34.0232, -84.3616);

    /// <summary>
    /// Show the day's route on a real street map on the Day plan page. The browser then downloads map tiles from an outside
    /// service (OpenStreetMap), which learns which area is viewed. On by default; set App:ShowStreetMap to false
    /// to turn it off, for example if real customer locations should not be shown on an outside map.
    /// </summary>
    public bool ShowStreetMap { get; init; } = true;

    /// <summary>
    /// Demo only. False (the default): the Demo database is wiped and re-seeded on every start, so the public demo always
    /// begins the same. True (App:KeepDemoData): the Demo database is kept between starts, so edits on the Customers,
    /// Employees, Crews and plan pages stay, which makes testing easier. It is still wiped and re-seeded if the saved
    /// database does not match the current version of the app (a new table or column). Ignored in Private mode.
    /// </summary>
    public bool KeepDemoData { get; init; }
}
