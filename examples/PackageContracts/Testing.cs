using Aion;
using Aion.Testing;

var series = TimeSeries<int>.Create(Granularity.Day);
series.SetSegment(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(2), 3);

TimeSeriesAssert.HasGranularity(series, expectedGranularity: Granularity.Day);
series.Should().HaveGranularity(expectedGranularity: Granularity.Day).And.HaveCount(2);
