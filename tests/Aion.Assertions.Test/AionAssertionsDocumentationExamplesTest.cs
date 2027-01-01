using Aion.Assertions;

namespace Aion.Assertions.Test;

public sealed class AionAssertionsDocumentationExamplesTest
{
    [Fact]
    public void ReadmeAssertionFlowSupportsStaticAndFluentAssertions()
    {
        var start = DateTimeOffset.UnixEpoch;
        var expected = TimeSeries<double>.Create(Granularity.Hour);
        var actual = TimeSeries<double>.Create(Granularity.Hour);
        expected.SetSegment(start, start.AddHours(3), value: 5.0);
        actual.SetSegment(start, start.AddHours(3), value: 5.01);

        TimeSeriesAssert.Equal(expected, actual, tolerance: 0.05);
        TimeSeriesAssert.ValueAtCloseTo(actual, start.AddHours(1), expectedValue: 5.0, tolerance: 0.05);

        actual.Should()
            .HaveGranularity(Granularity.Hour)
            .And.HaveCount(3)
            .And.ContainValueAt(start.AddHours(2), expectedValue: 5.0, tolerance: 0.05)
            .And.BeEquivalentTo(expected, tolerance: 0.05)
            .And.HaveAllValuesGreaterThan(4.0)
            .And.HaveNoGaps();
    }
}
