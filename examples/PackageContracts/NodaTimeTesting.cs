using Aion;
using Aion.NodaTime;
using Aion.NodaTime.Testing;
using Aion.Testing;
using NodaTime;

var first = Instant.FromUtc(2026, 10, 25, 0, 0);
var second = first + Duration.FromHours(1);
var series = NodaTimeSeries<int>.Create(Granularity.Hour, timeZone: DateTimeZoneProviders.Tzdb["Europe/Berlin"]);
series[first] = 0;
series[second] = 7;
IReadOnlyNodaTimeSeries<int> readings = series;

NodaTimeSeriesAssert.HasDateRange(readings, first, second);
NodaTimeSeriesAssert.ValueAt(readings, first, 0);
NodaTimeSeriesAssert.ValueAt(readings, second, 7);
NodaTimeSeriesAssert.HasChangePointCount(readings, first, second, expectedCount: 2);
NodaTimeSeriesAssert.IsCompleteBetween(readings, first, second + Duration.FromHours(1));
NodaTimeSeriesAssert.HasGapCount(readings, expectedCount: 0);

try
{
    NodaTimeSeriesAssert.ValueAt(readings, second, 0);
    throw new InvalidOperationException("Expected a failure at the second instant.");
}
catch (TimeSeriesAssertionException failure) when (failure.Message.Contains("2026-10-25T01:00:00Z", StringComparison.Ordinal))
{
    Console.WriteLine(failure.Message);
}
