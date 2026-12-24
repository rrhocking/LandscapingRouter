namespace LandscapingRouter.Application;

/// <summary>
/// Slows down guessing. The first few wrong tries are free; after that every further wrong try locks the door for
/// longer (the wait doubles each time, up to a ceiling). A right try clears the count. Safe to share between threads.
/// </summary>
public sealed class AttemptLimiter(TimeProvider clock, int freeAttempts, TimeSpan baseDelay, TimeSpan maxDelay)
{
    private readonly object sync = new();
    private int failures;
    private DateTimeOffset lockedUntil = DateTimeOffset.MinValue;

    /// <summary>Is the door shut right now? If so, <paramref name="remaining"/> says for how much longer.</summary>
    public bool IsLocked(out TimeSpan remaining)
    {
        lock (sync)
        {
            remaining = lockedUntil - clock.GetUtcNow();
            if (remaining > TimeSpan.Zero)
                return true;

            remaining = TimeSpan.Zero;
            return false;
        }
    }

    public void RecordFailure()
    {
        lock (sync)
        {
            failures++;
            if (failures < freeAttempts)
                return;

            // The exponent is capped so the arithmetic can never overflow, however many tries there are.
            var doublings = Math.Min(failures - freeAttempts, 20);
            var ticks = Math.Min(baseDelay.Ticks * Math.Pow(2, doublings), maxDelay.Ticks);
            lockedUntil = clock.GetUtcNow() + TimeSpan.FromTicks((long)ticks);
        }
    }

    public void RecordSuccess()
    {
        lock (sync)
        {
            failures = 0;
            lockedUntil = DateTimeOffset.MinValue;
        }
    }
}

/// <summary>
/// One limiter shared by every visitor (registered as a singleton). The per-session limiter stops one browser
/// from guessing quickly, but opening a new tab starts a fresh session, so this one watches the whole site.
/// </summary>
public sealed class GlobalEditAttempts(TimeProvider clock)
{
    public AttemptLimiter Limiter { get; } = new(clock, freeAttempts: 30, baseDelay: TimeSpan.FromMinutes(1), maxDelay: TimeSpan.FromMinutes(15));
}
