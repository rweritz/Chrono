using Aion;
using Aion.Generation;
using Aion.Testing;

var fixture = AionTimeSeriesGenerator.For<int>()
    .StartingAt(DateTimeOffset.UnixEpoch).WithCount(3).Constant(0);
var series = TimeSeriesGenerator.Composite(fixture, fixture, (left, right) => left + right).Build();
TimeSeriesAssert.HasCount(series, 3);
series.Should().HaveGranularity(Granularity.Hour).And.HaveNoGaps();
