using FluentAssertions;

namespace Aion.Generation.Test;

public sealed class GenerationScenariosTest
{
    private static readonly DateTimeOffset _start = DateTimeOffset.UnixEpoch;

    [Fact]
    public void SparseCompositeCombinesTrendAndWaveBeforeOmittingSeededGaps()
    {
        var baseline = TimeSeriesGenerator.LinearTrend<double>(Granularity.Hour)
            .WithStart(_start).WithCount(5).WithInitialValue(10).WithStep(0.5);
        var waveform = TimeSeriesGenerator.Sawtooth<double>(Granularity.Hour)
            .WithStart(_start).WithCount(5).WithAmplitude(2).WithCycleLength(4);

        var series = TimeSeriesGenerator.Sparse(TimeSeriesGenerator.Composite(baseline, waveform, (l, r) => l + r))
            .WithSeed(42).WithGapProbability(0.25).Build();

        series.GetPoints().Should().Equal(new TimeSeriesPoint<double>(_start, 10),
            new TimeSeriesPoint<double>(_start.AddHours(3), 13));
    }

    [Fact]
    public void ExplicitGapsPreserveStoredZeroAndDoNotShiftSubsequentSamples()
    {
        var baseline = TimeSeriesGenerator.For<int>().WithStart(_start).WithCount(6).LinearTrend(0, 2);
        var gapped = TimeSeriesGenerator.Sparse(baseline).WithSeed(1234).WithGapProbability(0)
            .WithGap(_start.AddMinutes(30), _start.AddHours(4));

        gapped.Build().GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(_start, 0),
            new TimeSeriesPoint<int>(_start.AddHours(4), 8),
            new TimeSeriesPoint<int>(_start.AddHours(5), 10));
        baseline.Build().Count.Should().Be(6);
    }

    [Fact]
    public void IrregularInstantsAreExactOrderedAndSnapshotted()
    {
        var stamps = new[] { _start.AddTicks(-3), _start.AddTicks(2), _start.AddHours(3).AddTicks(7) };
        var builder = TimeSeriesGenerator.Irregular<int>(stamps).LinearTrend(0, 3)
            .WithGap(_start, _start.AddTicks(3));
        stamps[0] = _start;

        builder.Build().GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(_start.AddTicks(-3), 0),
            new TimeSeriesPoint<int>(_start.AddHours(3).AddTicks(7), 6));
        FluentActions.Invoking(() => TimeSeriesGenerator.Irregular<int>(_start, _start))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => TimeSeriesGenerator.Irregular<int>(_start, _start.AddTicks(-1)))
            .Should().Throw<ArgumentException>();
    }

    [Fact]
    public void BoundedStepwiseCoversBothLimitsAndRetainsItsChanges()
    {
        var end = _start.AddHours(4);
        var changes = new[] { (Timestamp: _start.AddHours(2), Value: 2), (Timestamp: end, Value: 3) };
        var builder = TimeSeriesGenerator.BoundedStepwise(Granularity.Hour, _start, end, 0, changes)
            .WithProfile(TimeSeriesProfile.MemoryEfficient);
        changes[0].Value = -1;

        var series = builder.Build();
        series.MinDate.Should().Be(_start);
        series.MaxDate.Should().Be(end);
        series.IsContiguous.Should().BeTrue();
        series.GetValues().Should().Equal(0, 0, 2, 2, 3);
        series.GetChangePoints().Should().Equal(
            new TimeSeriesPoint<int>(_start, 0), new TimeSeriesPoint<int>(_start.AddHours(2), 2),
            new TimeSeriesPoint<int>(end, 3));
        TimeSeriesGenerator.BoundedStepwise(Granularity.Hour, _start, _start, 0)
            .Build().GetValues().Should().Equal(0);
        FluentActions.Invoking(() => TimeSeriesGenerator.Sparse(builder)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => TimeSeriesGenerator.BoundedStepwise(Granularity.Hour, end, _start, 0))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => TimeSeriesGenerator.BoundedStepwise(Granularity.Hour, _start, end, 0,
            (_start.AddMinutes(5), 1)).Build()).Should().Throw<ArgumentException>();
    }
}
