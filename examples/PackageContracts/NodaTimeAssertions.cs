using Aion;
using Aion.NodaTime;
using Aion.NodaTime.Assertions;
using Aion.Assertions;
using FluentAssertions;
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

series.Should().HaveCount(2).And.ContainValueAt(second, 7);
readings.Should().HaveDateRange(first, second).And.BeCompleteBetween(first, second + Duration.FromHours(1));

var native = TimeSeries<int>.Create(Granularity.Hour);
native[first.ToDateTimeOffset()] = 0;
IReadOnlyTimeSeries<int> nativeView = native;
native.Should().HaveCount(1).And.BeStructurallyEquivalentTo(nativeView, tolerance: 0);
nativeView.Should().BeEquivalentTo(native, tolerance: 0).And.ContainValueAt(first.ToDateTimeOffset(), 0);
readings.Count.Should().Be(2);

var utc = NodaTimeSeries<int>.Create(Granularity.Hour);
utc[first] = 0;
utc[second] = 7;
NodaTimeSeriesAssert.Equal(utc, readings, absoluteTolerance: 0, relativeTolerance: 0.01);
NodaTimeSeriesAssert.TimestampsEqual(utc, readings);
NodaTimeSeriesAssert.ValuesEqual(utc, readings);
readings.Should().BeEquivalentTo(utc, absoluteTolerance: 0, relativeTolerance: 0.01).And.HaveSameTimestampsAs(utc);
try
{
    NodaTimeSeriesAssert.CalendarEqual(utc, readings);
    throw new InvalidOperationException("Expected a calendar mismatch.");
}
catch (TimeSeriesAssertionException failure) when (failure.Message.Contains("Europe/Berlin", StringComparison.Ordinal))
{
    Console.WriteLine(failure.Message);
}

try
{
    NodaTimeSeriesAssert.ValueAt(readings, second, 0);
    throw new InvalidOperationException("Expected a failure at the second instant.");
}
catch (TimeSeriesAssertionException failure) when (failure.Message.Contains("2026-10-25T01:00:00Z", StringComparison.Ordinal))
{
    Console.WriteLine(failure.Message);
}
