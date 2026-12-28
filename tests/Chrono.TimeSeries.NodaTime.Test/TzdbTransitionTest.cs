using FluentAssertions;
using NodaTime;
using NodaTime.TimeZones;

namespace Chrono.TimeSeries.NodaTime.Test;

public class TzdbTransitionTest
{
    private static readonly Instant _start = Instant.FromUtc(2000, 1, 1, 0, 0);
    private static readonly Instant _end = Instant.FromUtc(2031, 1, 1, 0, 0);

    public static IEnumerable<object[]> ZonesWithTransitions() =>
        TzdbDateTimeZoneSource.Default.CanonicalIdMap.Values.Distinct().Order()
            .Where(id => Transitions(DateTimeZoneProviders.Tzdb[id]).Any())
            .Select(id => new object[] { id });

    private static IEnumerable<Instant> Transitions(DateTimeZone zone)
    {
        var previous = zone.GetUtcOffset(_start);
        foreach (var interval in zone.GetZoneIntervals(_start, _end))
        {
            if (previous != interval.WallOffset)
                yield return interval.Start;
            previous = interval.WallOffset;
        }
    }

    [Theory]
    [MemberData(nameof(ZonesWithTransitions))]
    public void EveryOffsetChange_GroupsBoundaryTicksAndTransitionInTheExpectedDay(string zoneId)
    {
        var zone = DateTimeZoneProviders.Tzdb[zoneId];
        foreach (var transition in Transitions(zone))
        {
            // Use the provider's civil day API as the oracle, including dates on
            // either side of a date-line change. A skipped day has no observation.
            var date = transition.InZone(zone).Date;
            var starts = new List<Instant>();
            for (int day = -2; day <= 2; day++)
            {
                try
                {
                    starts.Add(zone.AtStartOfDay(date.PlusDays(day)).ToInstant());
                }
                catch (SkippedTimeException) { }
            }

            var source = NodaTimeSeries<int>.CreateIrregular();
            foreach (var start in starts)
            {
                if (start != starts[0])
                    source[start.PlusTicks(-1)] = 1;
                source[start] = 2;
                source[start.PlusTicks(1)] = 4;
            }

            source.TryGetValue(transition, out var existing);
            source[transition] = existing + 8;
            var transitionBucket = starts.FindLastIndex(start => start <= transition);
            var expected = starts.Select((start, index) => new NodaTimeSeriesPoint<int>(start,
                2 + 4 + (index + 1 < starts.Count ? 1 : 0) + (index == transitionBucket ? 8 : 0)));

            source.Sum(Granularity.Day, zone).GetPoints().Should().Equal(expected,
                "the offset changed in {0} at {1}", zoneId, transition);
        }
    }
}
