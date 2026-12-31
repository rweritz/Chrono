using FluentAssertions;

namespace Aion.Test;

public class IrregularTimeSeriesTest
{
    [Fact]
    public void Optimize_ShouldTrimUnusedCapacityAndAllowMoreInsertions()
    {
        var first = DateTimeOffset.UnixEpoch.AddTicks(3);
        var series = TimeSeries<double>.CreateIrregular(capacity: 100);
        series[first] = 4;
        series[first.AddTicks(2)] = 9;
        var reserved = series.GetStatistics().BufferBytes;
        series.Optimize();
        series.GetStatistics().BufferBytes.Should().BeLessThan(reserved);
        series.GetStatistics().AllocatedBlocks.Should().Be(0);
        series[first.AddTicks(1)] = 5;
        series.GetUtcPoints().Select(point => point.Value).Should().Equal(4, 5, 9);
    }

    [Fact]
    public void RemoveSegment_ShouldUseTheHalfOpenUtcRangeWithoutAssumingARegularGrid()
    {
        var start = DateTimeOffset.UnixEpoch.AddTicks(3);
        var end = start.AddHours(3).AddTicks(77);
        var series = TimeSeries<int>.CreateIrregular(capacity: 1);
        series[end] = 10;
        series[start] = 1;
        series[start.AddTicks(-1)] = 0;
        series[end.AddTicks(-1)] = 9;
        series[end.AddTicks(1)] = 11;
        series.RemoveSegment(start.ToOffset(TimeSpan.FromHours(-5)), end);

        series.Granularity.Should().Be(Granularity.NonStandard);
        series.Count.Should().Be(3);
        series.GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<int>(start.AddTicks(-1), 0),
            new TimeSeriesPoint<int>(end, 10),
            new TimeSeriesPoint<int>(end.AddTicks(1), 11));
        series.RemoveSegment(start, end);
        series.Count.Should().Be(3);
    }

    [Fact]
    public void IrregularObservations_ShouldRejectGridOnlyOperations()
    {
        var start = DateTimeOffset.UnixEpoch.AddTicks(3);
        var series = TimeSeries<int>.Create(Granularity.NonStandard);
        series[start] = 1;
        Assert.Throws<NotSupportedException>(() => series.SetSegment(start, start.AddHours(1), 7));
        Assert.Throws<NotSupportedException>(() => series.GetRuns().ToArray());
        series.GetUtcPoints().Should().Equal(new TimeSeriesPoint<int>(start, 1));
    }

    [Fact]
    public void Bucketing_ShouldIncludeIrregularTimestampsWithoutInventingObservations()
    {
        var start = DateTimeOffset.UnixEpoch;
        var series = TimeSeries<int>.CreateIrregular();
        series[start.AddTicks(-1)] = 4;
        series[start.AddTicks(1)] = 5;
        series[start.AddMinutes(59)] = 7;
        series[start.AddHours(2).AddSeconds(3)] = 9;

        series.Sum(Granularity.Hour).GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<int>(start.AddHours(-1), 4),
            new TimeSeriesPoint<int>(start, 12),
            new TimeSeriesPoint<int>(start.AddHours(2), 9));
        TimeSeriesAggregation.Count(series, Granularity.Hour).GetUtcPoints().Select(p => p.Value).Should().Equal(1, 2, 1);
        Assert.Throws<InvalidOperationException>(() => TimeSeriesAggregation.Resample(series, Granularity.Hour));
    }

    [Fact]
    public void IrregularMath_ShouldMatchUtcInstantsToTickPrecision()
    {
        var start = DateTimeOffset.UnixEpoch.AddTicks(42);
        var left = TimeSeries<decimal>.CreateIrregular();
        var right = TimeSeries<decimal>.Create(Granularity.NonStandard);
        left[start] = 10m;
        left[start.AddTicks(2)] = 3m;
        right[start.ToOffset(TimeSpan.FromHours(5))] = 5m;
        right[start.AddTicks(1)] = 2m;

        (left + right).GetUtcPoints().Should().Equal(new TimeSeriesPoint<decimal>(start, 15m));
        TimeSeriesMath.Subtract(left, right, MissingValuePolicy.UnionWithZero)
            .GetUtcPoints().Select(p => p.Value).Should().Equal(5m, -2m, 3m);
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(left, right, MissingValuePolicy.Throw));
    }
}
