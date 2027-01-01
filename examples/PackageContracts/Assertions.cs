using Aion;
using Aion.Assertions;
using FluentAssertions;

var series = TimeSeries<int>.Create(Granularity.Day);
var start = DateTimeOffset.UnixEpoch;
series[start] = 0;
series[start.AddDays(1)] = 3;

TimeSeriesAssert.HasGranularity(series, expectedGranularity: Granularity.Day);
TimeSeriesAssert.HasCount(series, expectedCount: 2);
TimeSeriesAssert.HasNoGaps(series);
TimeSeriesAssert.IsCompleteBetween(series, start, start.AddDays(2));
TimeSeriesAssert.HasGapBetween(series, start.AddDays(2), start.AddDays(3));
TimeSeriesAssert.ValueAt(series, start, 0);
TimeSeriesAssert.MeanCloseTo(series, expectedMean: 1, tolerance: 0);

var compact = TimeSeries<int>.Create(Granularity.Day, TimeSeriesProfile.MemoryEfficient);
compact[start] = 0;
compact[start.AddDays(1)] = 3;
TimeSeriesAssert.Equal(series, compact);
TimeSeriesAssert.Equal(series, compact, absoluteTolerance: 0, relativeTolerance: 0.01);
TimeSeriesAssert.TimestampsEqual(series, compact);
TimeSeriesAssert.ValuesEqual(series, compact, tolerance: 0);
TimeSeriesAssert.CalendarEqual(series, compact);

series.Should().HaveCount(2).And.BeStructurallyEquivalentTo(compact, tolerance: 0);
IReadOnlyTimeSeries<int> readings = compact;
readings.Should().BeEquivalentTo(series).And.HaveSameCalendarAs(series).And.BeCompleteBetween(start, start.AddDays(2));

try
{
    TimeSeriesAssert.HasNoValueAt(series, start);
    throw new InvalidOperationException("Expected a failure for the stored zero.");
}
catch (TimeSeriesAssertionException failure) when (failure.Message.Contains("Actual 0", StringComparison.Ordinal))
{
    Console.WriteLine(failure.Message);
}
