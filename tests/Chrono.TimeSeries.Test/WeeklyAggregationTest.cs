using FluentAssertions;

namespace Chrono.TimeSeries.Test;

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
        var series = new SlotTimeSeries<int>(Period.Day);
        for (var i = -1; i <= 7; i++)
            series[monday.AddDays(i).ToOffset(TimeSpan.FromHours(-5))] = i + 2;

        TimeSeriesAggregation.Sum(series, Period.Week).GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(monday.AddDays(-7), 1),
            new TimeSeriesPoint<int>(monday, 35),
            new TimeSeriesPoint<int>(monday.AddDays(7), 9));
        TimeSeriesAggregation.Count(series, Period.Week).GetPoints().Select(p => p.Value)
            .Should().Equal(1, 7, 1);
    }

    [Fact]
    public void WeeklyResample_ShouldAssignThursdayAndNextMondayToSeparateBuckets()
    {
        var monday = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var series = new SlotTimeSeries<int>(Period.Day)
        {
            [monday.AddDays(3)] = 4,
            [monday.AddDays(7)] = 8
        };

        TimeSeriesAggregation.TryResampleAsSlotTimeSeries(series, Period.Week, out var result).Should().BeTrue();
        result!.GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(monday, 4),
            new TimeSeriesPoint<int>(monday.AddDays(7), 8));
        TimeSeriesAggregation.Resample(series, Period.Week).GetPoints().Should().Equal(result.GetPoints());
    }

    [Theory]
    [InlineData(Period.FiveMinutes)]
    [InlineData(Period.QuaterHour)]
    [InlineData(Period.HalfHour)]
    [InlineData(Period.Hour)]
    [InlineData(Period.HalfDay)]
    [InlineData(Period.Day)]
    [InlineData(Period.Week)]
    public void SparseWeeklySum_ShouldMatchTheUtcGridAndSkipEmptyWeeks(Period period)
    {
        var monday = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var first = PeriodGrid.FloorToBucket(monday.AddDays(3), period);
        var last = PeriodGrid.AddPeriods(monday.AddDays(7), period, -1);
        var series = new SlotTimeSeries<int>(period);
        series[first] = 4;
        if (last != first)
            series[last] = 6;
        series[monday.AddDays(14)] = 2;

        TimeSeriesAggregation.Sum(series, Period.Week).GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(monday, last == first ? 4 : 10),
            new TimeSeriesPoint<int>(monday.AddDays(14), 2));
    }
}
