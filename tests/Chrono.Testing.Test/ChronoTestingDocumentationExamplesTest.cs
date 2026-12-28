using Chrono.TimeSeries;
using Chrono.Testing;

namespace Chrono.Testing.Test;

public sealed class ChronoTestingDocumentationExamplesTest
{
    [Fact]
    public void ReadmeGeneratorFlowBuildsDeterministicSparseCompositeData()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var baseline = TimeSeriesGenerator
            .LinearTrend<double>(Granularity.Hour)
            .WithStart(start)
            .WithCount(5)
            .WithInitialValue(10.0)
            .WithStep(0.5);

        var waveform = TimeSeriesGenerator
            .Sawtooth<double>(Granularity.Hour)
            .WithStart(start)
            .WithCount(5)
            .WithBaseline(0.0)
            .WithAmplitude(2.0)
            .WithCycleLength(4);

        var series = TimeSeriesGenerator
            .Sparse(TimeSeriesGenerator.Composite(baseline, waveform, (left, right) => left + right))
            .WithSeed(42)
            .WithGapProbability(0.25)
            .Build();

        TimeSeriesAssert.HasPeriod(series, Granularity.Hour);
        TimeSeriesAssert.AllValuesInRange(series, min: 10.0, max: 14.0);
        Assert.True(series.Count is > 0 and < 5);
        Assert.False(series.TryGetValue(start.AddHours(2), out _));
    }

    [Fact]
    public void ReadmeAssertionFlowSupportsStaticAndFluentAssertions()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var expected = ChronoTimeSeriesGenerator
            .For<double>()
            .WithPeriod(Granularity.Hour)
            .StartingAt(start)
            .WithCount(3)
            .LinearTrend(initialValue: 5.0, step: 1.5)
            .Build();

        var actual = ChronoTimeSeriesGenerator
            .For<double>()
            .WithPeriod(Granularity.Hour)
            .StartingAt(start)
            .WithCount(3)
            .LinearTrend(initialValue: 5.01, step: 1.5)
            .Build();

        TimeSeriesAssert.Equal(expected, actual, tolerance: 0.05);
        TimeSeriesAssert.ValueAtCloseTo(actual, start.AddHours(1), expectedValue: 6.5, tolerance: 0.05);

        actual.Should()
            .HavePeriod(Granularity.Hour)
            .And.HaveCount(3)
            .And.ContainValueAt(start.AddHours(2), expectedValue: 8.0, tolerance: 0.05)
            .And.BeEquivalentTo(expected, tolerance: 0.05)
            .And.HaveAllValuesGreaterThan(4.0)
            .And.HaveNoGaps();
    }
}
