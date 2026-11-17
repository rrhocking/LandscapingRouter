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
}
