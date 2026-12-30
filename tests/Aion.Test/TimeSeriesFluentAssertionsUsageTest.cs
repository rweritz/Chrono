using Aion.Testing;
using FluentAssertions;

namespace Aion.Test;

public sealed class TimeSeriesFluentAssertionsUsageTest
{
    [Fact]
    public void DoubleSeriesShouldResolveToPublicAionTestingFluentAssertions()
    {
        var start = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<double>.Create(Granularity.Hour);
        series[start] = 1.0;
        series[start.AddHours(1)] = 2.0;

        series.Should()
            .HaveCount(2)
            .And.HaveGranularity(Granularity.Hour)
            .And.ContainValueAt(start.AddHours(1), 2.01, tolerance: 0.05);
    }
}
