using LandscapingRouter.Domain;

namespace LandscapingRouter.Application;

/// <summary>
/// Splits one day's houses between crews by area, keeping the work about equal.
/// The houses are put in order by compass direction around the depot, starting after the widest empty gap so a
/// neighbourhood is not cut in two for no reason, and the line is then cut into pieces that each hold about the same
/// number of minutes. Every crew that can have work gets at least one house. Pure logic with no database, clock or page code, so it is easy to unit test.
/// </summary>
public static class CrewSplitter
{
    /// <summary>
    /// Returns exactly <paramref name="crewCount"/> groups (a group can be empty when there are fewer houses than crews),
    /// in sweep order. The same input always gives the same answer.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<Customer>> Split(
        IReadOnlyList<Customer> stops, int crewCount, GeoPoint depot, Func<Customer, int> minutes)
    {
        crewCount = Math.Max(1, crewCount);

        var groups = Enumerable.Range(0, crewCount).Select(_ => new List<Customer>()).ToList();
        if (stops.Count == 0)
            return groups;

        var sweep = InSweepOrder(stops, depot);

        // Only as many crews as there are houses can have work, and they are the first ones in the list.
        var working = Math.Min(crewCount, sweep.Count);

        // Each house goes to the crew whose share of the day's minutes holds the middle of that house's own minutes.
        // Using the middle (not the start) keeps a long visit from tipping a whole group over by itself.
        var weights = sweep.Select(c => Math.Max(1, minutes(c))).ToList();
        double total = weights.Sum();
        var share = total / working;

        double before = 0;
        var previous = 0;
        for (var i = 0; i < sweep.Count; i++)
        {
            var middle = before + weights[i] / 2.0;
            var wanted = (int)(middle / share);

            // Groups never skip one, and enough houses are always left over for the groups still to come, so
            // every working crew gets at least one house.
            var lowest = Math.Max(previous, working - (sweep.Count - i));
            var highest = Math.Min(previous + 1, working - 1);
            var crew = Math.Clamp(wanted, lowest, highest);

            groups[crew].Add(sweep[i]);
            previous = crew;
            before += weights[i];
        }

        return groups.Select(g => (IReadOnlyList<Customer>)g).ToList();
    }

    // The houses ordered by direction from the depot. The circle is opened at its widest empty gap.
    private static List<Customer> InSweepOrder(IReadOnlyList<Customer> stops, GeoPoint depot)
    {
        var cosLat = Math.Cos(depot.Latitude * Math.PI / 180);
        double Angle(Customer c) => Math.Atan2(c.Latitude - depot.Latitude, (c.Longitude - depot.Longitude) * cosLat);

        var ordered = stops.OrderBy(Angle).ThenBy(c => c.Id).ToList();
        if (ordered.Count < 3)
            return ordered;

        // Find the biggest gap between neighbours, counting the gap that wraps from the last house round to the first.
        var angles = ordered.Select(Angle).ToList();
        var widest = 0.0;
        var start = 0;
        for (var i = 0; i < ordered.Count; i++)
        {
            var next = (i + 1) % ordered.Count;
            var gap = next == 0 ? angles[0] + 2 * Math.PI - angles[i] : angles[next] - angles[i];
            if (gap > widest)
            {
                widest = gap;
                start = next;
            }
        }

        return ordered.Skip(start).Concat(ordered.Take(start)).ToList();
    }
}
