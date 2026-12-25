using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class RunAggregationTest
{
    [Theory]
    [InlineData(Period.Hour, Period.Day)]
    [InlineData(Period.Day, Period.Week)]
    [InlineData(Period.Day, Period.Month)]
    [InlineData(Period.Week, Period.Month)]
    [InlineData(Period.Month, Period.QuaterYear)]
    [InlineData(Period.Month, Period.Year)]
    [InlineData(Period.Month, Period.Week)]
    [InlineData(Period.Hour, Period.FiveMinutes)]
    public void Aggregate_ShouldMatchPerSlotReference(Period period, Period target)
    {
        var start = PeriodGrid.FloorToBucket(DateTimeOffset.UnixEpoch.AddDays(-48).AddHours(7), period);
        DateTimeOffset At(int slot) => PeriodGrid.AddPeriods(start, period, slot);
        var source = TimeSeries<double>.Create(period, TimeSeriesProfile.MemoryEfficient);
        source.SetSegment(start, At(151), 0.1);
        source.SetSegment(At(13), At(53), -7);
        source.SetSegment(At(75), At(99), 1.5);
        source[At(150)] = 9;

        var buckets = Enumerable.Range(0, 151).Select(At)
            .GroupBy(t => PeriodGrid.FloorToBucket(t, target), t => source[t]).ToArray();
        Check(TimeSeriesAggregation.Sum(source, target), b => b.Aggregate(0d, (a, v) => a + v));
        Check(TimeSeriesAggregation.Average(source, target), b => b.Aggregate(0d, (a, v) => a + v) / b.Count());
        Check(TimeSeriesAggregation.Min(source, target), b => b.Min());
        Check(TimeSeriesAggregation.Max(source, target), b => b.Max());
        Check(TimeSeriesAggregation.Count(source, target), b => b.Count());
        Check(TimeSeriesAggregation.Aggregate<double, double, OrderedAccumulator>(source, target),
            b => b.Aggregate(0d, (a, v) => a * 2 + v));
        if (buckets.All(b => b.Count() == 1))
            Check(TimeSeriesAggregation.Resample(source, target), b => b.Single());
        else
            Assert.Throws<InvalidOperationException>(() => TimeSeriesAggregation.Resample(source, target));

        void Check<T>(TimeSeries<T> result, Func<IEnumerable<double>, T> reduce)
            where T : struct, System.Numerics.INumber<T>
        {
            result.Profile.Should().Be(source.Profile);
            result.Period.Should().Be(target);
            result.MinDate.Should().Be(buckets[0].Key);
            result.MaxDate.Should().Be(buckets[^1].Key);
            var expected = buckets.Select(b => new TimeSeriesPoint<T>(b.Key, reduce(b))).ToArray();
            result.GetPoints().Should().Equal(expected);
        }
    }

    [Fact]
    public void Aggregate_ShouldSplitAtMidnightAndIncludeLastSlot()
    {
        var start = DateTimeOffset.UnixEpoch;
        var source = TimeSeries<int>.Create(Period.Hour, TimeSeriesProfile.MemoryEfficient);
        source.SetSegment(start, start.AddHours(49), 5);
        source.SetSegment(start.AddDays(1), start.AddDays(2), 3);
        TimeSeriesAggregation.Sum(source, Period.Day).GetPoints().Select(p => p.Value).Should().Equal(120, 72, 5);
        TimeSeriesAggregation.Average(source, Period.Day).GetPoints().Select(p => p.Value).Should().Equal(5, 3, 5);
        TimeSeriesAggregation.Count(source, Period.Day).GetPoints().Select(p => p.Value).Should().Equal(24, 24, 1);
    }

    [Fact]
    public void Aggregate_ShouldPreserveOverflowAndCountConversion()
    {
        var start = DateTimeOffset.UnixEpoch;
        var decimals = TimeSeries<decimal>.Create(Period.Hour, TimeSeriesProfile.MemoryEfficient);
        decimals.SetSegment(start, start.AddHours(2), decimal.MaxValue);
        Assert.Throws<OverflowException>(() => TimeSeriesAggregation.Sum(decimals, Period.Day));
        var bytes = TimeSeries<byte>.Create(Period.FiveMinutes, TimeSeriesProfile.MemoryEfficient);
        bytes.SetSegment(start, start.AddDays(1), 1);
        Assert.Throws<OverflowException>(() => TimeSeriesAggregation.Average(bytes, Period.Day));
    }

    [Fact]
    public void Aggregate_ShouldNotConstructBoundaryAfterLastRepresentableMonth()
    {
        var end = new DateTimeOffset(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);
        var source = TimeSeries<int>.Create(Period.Day, TimeSeriesProfile.MemoryEfficient);
        source.SetSegment(end.AddDays(-31), end, 2);
        source[end] = 2;
        TimeSeriesAggregation.Sum(source, Period.Month).GetPoints().Select(p => p.Value).Should().Equal(2, 62);
    }

    private struct OrderedAccumulator : IAggregator<double, double>
    {
        private double _value;
        public void Reset() => _value = 0;
        public void Add(double value) => _value = _value * 2 + value;
        public double Complete(int count) => _value;
    }
}
