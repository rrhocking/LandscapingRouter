namespace LandscapingRouter.Tests;

/// <summary>A clock the test moves by hand, so waits and expiries can be checked without sleeping.</summary>
internal sealed class TestClock : TimeProvider
{
    private DateTimeOffset now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public void Advance(TimeSpan by) => now += by;
}
