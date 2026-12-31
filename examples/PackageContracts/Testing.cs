using Aion;
using Aion.Testing;

var series = AionTimeSeriesGenerator.For<int>()
    .WithGranularity(granularity: Granularity.Day)
    .StartingAt(DateTimeOffset.UnixEpoch)
    .WithCount(2)
    .Constant(3)
    .Build();

TimeSeriesAssert.HasGranularity(series, expectedGranularity: Granularity.Day);
series.Should().HaveGranularity(expectedGranularity: Granularity.Day).And.HaveCount(2);
