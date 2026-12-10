namespace LandscapingRouter.Infrastructure;

/// <summary>
/// A self-imposed limit on how many requests the app sends to the routing service. The free plan allows 2,000 a day
/// and 40 a minute, and repeatedly going over can get the key blocked. The app stays well under that, so a visitor
/// clicking through many days cannot use up the quota: past the limit the app simply shows straight lines.
/// </summary>
public sealed class RequestBudget(int perMinute, int perDay, TimeProvider clock)
{
    private readonly object gate = new();
    private readonly Queue<DateTimeOffset> taken = new();

    /// <summary>Counts one request and returns true if it is within both limits; otherwise returns false and counts nothing.</summary>
    public bool TryTake()
    {
        var now = clock.GetUtcNow();

        lock (gate)
        {
            while (taken.Count > 0 && now - taken.Peek() >= TimeSpan.FromDays(1))
                taken.Dequeue();

            if (taken.Count >= perDay)
                return false;

            var lastMinute = taken.Count(t => now - t < TimeSpan.FromMinutes(1));
            if (lastMinute >= perMinute)
                return false;

            taken.Enqueue(now);
            return true;
        }
    }
}
