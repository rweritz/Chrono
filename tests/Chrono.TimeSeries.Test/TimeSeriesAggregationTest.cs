using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class TimeSeriesAggregationTest
{
    [Fact]
    public void WeeklySum_ShouldUseUtcMondaysBeforeUnixEpoch()
    {
        var monday = new DateTimeOffset(1969, 12, 29, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<int>.Create(Granularity.Hour);
        series[monday.AddHours(-1).ToOffset(TimeSpan.FromHours(2))] = 1;
        series[monday] = 2;
        series[DateTimeOffset.UnixEpoch] = 3;

        var sum = TimeSeriesAggregation.Sum(series, Granularity.Week);

        sum.Count.Should().Be(2);
        sum[monday.AddDays(-7)].Should().Be(1);
        sum[monday].Should().Be(5);
    }

    [Fact]
    public void AggregateRegular_FiveMinutesToHour_SumAverageCount_ShouldWork()
    {
        var start = new DateTimeOffset(2022, 2, 6, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<int>.Create(Granularity.FiveMinutes);

        for (var i = 0; i < 12; i++)
            series[start.AddMinutes(5 * i)] = i + 1;

        var sum = TimeSeriesAggregation.Sum(series, Granularity.Hour);
        var avg = TimeSeriesAggregation.Average(series, Granularity.Hour);
        var cnt = TimeSeriesAggregation.Count(series, Granularity.Hour);

        sum.Count.Should().Be(1);
        sum[start].Should().Be(78);
        avg[start].Should().Be(6);
        cnt[start].Should().Be(12);
    }

    [Fact]
    public void AggregateDecimal_FiveMinutesToHour_Max_ShouldWork()
    {
        var start = new DateTimeOffset(2022, 2, 6, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<decimal>.Create(Granularity.FiveMinutes);

        for (var i = 0; i < 12; i++)
            series[start.AddMinutes(5 * i)] = i + 0.5m;

        var max = TimeSeriesAggregation.Max(series, Granularity.Hour);

        max.Count.Should().Be(1);
        max[start].Should().Be(11.5m);
    }

    [Fact]
    public void Aggregation_ShouldCountOnlyExplicitPoints()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var middle = start.AddMinutes(30);
        var series = TimeSeries<int>.Create(Granularity.FiveMinutes);

        series[start] = 1;
        series[middle] = 2;

        var sum = TimeSeriesAggregation.Sum(series, Granularity.Hour);
        var count = TimeSeriesAggregation.Count(series, Granularity.Hour);

        sum.Count.Should().Be(1);
        sum[start].Should().Be(3);
        count[start].Should().Be(2);
    }

    [Fact]
    public void Aggregation_ShouldSkipEmptyBuckets()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var emptyBucket = start.AddHours(1);
        var end = start.AddHours(2);

        var slots = TimeSeries<int>.Create(Granularity.FiveMinutes);
        slots[start] = 3;
        slots[end] = 9;

        var result = TimeSeriesAggregation.Sum(slots, Granularity.Hour);

        result.GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 3),
            new TimeSeriesPoint<int>(end, 9));
        result.TryGetValue(emptyBucket, out _).Should().BeFalse();
    }

    [Fact]
    public void Aggregation_ShouldIncludeAllSlotsOfASegment()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var midpoint = start.AddMinutes(30);
        var end = start.AddMinutes(55);
        var series = TimeSeries<int>.Create(Granularity.FiveMinutes, TimeSeriesProfile.MemoryEfficient);
        series.SetSegment(start, end.AddMinutes(5), 1);

        series.SetSegment(midpoint, end.AddMinutes(5), 2);

        var sum = TimeSeriesAggregation.Sum(series, Granularity.Hour);
        var count = TimeSeriesAggregation.Count(series, Granularity.Hour);

        sum.MinDate.Should().Be(start);
        sum.MaxDate.Should().Be(start);
        sum[start].Should().Be(18);
        count[start].Should().Be(12);
    }
}
