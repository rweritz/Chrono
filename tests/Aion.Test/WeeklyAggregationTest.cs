using FluentAssertions;

namespace Aion.Test;

public class WeeklyAggregationTest
{
    [Theory]
    [InlineData(1969, 12, 22)]
    [InlineData(1969, 12, 29)]
    [InlineData(1970, 1, 5)]
    [InlineData(2024, 1, 1)]
    public void DailySum_ShouldGroupMondayThroughSundayInUtc(int year, int month, int day)
    {
        var monday = new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<int>.Create(Granularity.Day);
        for (var i = -1; i <= 7; i++)
            series[monday.AddDays(i).ToOffset(TimeSpan.FromHours(-5))] = i + 2;

        TimeSeriesAggregation.Sum(series, Granularity.Week).GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<int>(monday.AddDays(-7), 1),
            new TimeSeriesPoint<int>(monday, 35),
            new TimeSeriesPoint<int>(monday.AddDays(7), 9));
        TimeSeriesAggregation.Count(series, Granularity.Week).GetUtcPoints().Select(p => p.Value)
            .Should().Equal(1, 7, 1);
    }

    [Fact]
    public void WeeklyResample_ShouldAssignThursdayAndNextMondayToSeparateBuckets()
    {
        var monday = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<int>.Create(Granularity.Day);
        series[monday.AddDays(3)] = 4;
        series[monday.AddDays(7)] = 8;

        TimeSeriesAggregation.Resample(series, Granularity.Week).GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<int>(monday, 4),
            new TimeSeriesPoint<int>(monday.AddDays(7), 8));
    }

    [Theory]
    [InlineData(Granularity.FiveMinutes)]
    [InlineData(Granularity.QuaterHour)]
    [InlineData(Granularity.HalfHour)]
    [InlineData(Granularity.Hour)]
    [InlineData(Granularity.HalfDay)]
    [InlineData(Granularity.Day)]
    [InlineData(Granularity.Week)]
    public void SparseWeeklySum_ShouldMatchTheUtcGridAndSkipEmptyWeeks(Granularity granularity)
    {
        var monday = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var first = GranularityGrid.FloorTo(monday.AddDays(3), granularity);
        var last = GranularityGrid.AddIntervals(monday.AddDays(7), granularity, -1);
        var series = TimeSeries<int>.Create(granularity);
        series[first] = 4;
        if (last != first)
            series[last] = 6;
        series[monday.AddDays(14)] = 2;

        TimeSeriesAggregation.Sum(series, Granularity.Week).GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<int>(monday, last == first ? 4 : 10),
            new TimeSeriesPoint<int>(monday.AddDays(14), 2));
    }
}
