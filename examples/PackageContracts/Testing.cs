using Aion;
using Aion.Testing;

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

try
{
    TimeSeriesAssert.HasNoValueAt(series, start);
    throw new InvalidOperationException("Expected a failure for the stored zero.");
}
catch (TimeSeriesAssertionException failure) when (failure.Message.Contains("Actual 0", StringComparison.Ordinal))
{
    Console.WriteLine(failure.Message);
}
