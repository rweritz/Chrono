using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class CalendarAggregationTest
{
    [Fact]
    public void Aggregate_MonthToYear_ShouldWork()
    {
        var jan = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<int>.Create(Period.Month);

        for (var i = 0; i < 12; i++)
            series[jan.AddMonths(i)] = i + 1;

        var year = TimeSeriesAggregation.Sum(series, Period.Year);

        year.Count.Should().Be(1);
        year[new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero)].Should().Be(78);
    }

    [Theory]
    [InlineData(Period.Month, Period.QuaterYear)]
    [InlineData(Period.QuaterYear, Period.HalfYear)]
    [InlineData(Period.HalfYear, Period.Year)]
    [InlineData(Period.Month, Period.Year)]
    [InlineData(Period.Month, Period.Day)]
    [InlineData(Period.Week, Period.Month)]
    public void Aggregate_AcrossEpochWithGaps_ShouldMatchUtcBuckets(Period sourcePeriod, Period targetPeriod)
    {
        var series = TimeSeries<int>.Create(sourcePeriod, new TimeSeriesOptions { AlignMode = AlignMode.Truncate });
        var epoch = DateTimeOffset.UnixEpoch;
        foreach (var offset in new[] { -25, -2, -1, 0, 1, 2, 25 })
            series[epoch.AddMonths(offset).AddDays(12)] = offset;

        var expected = series.GetPoints()
            .GroupBy(point => PeriodGrid.FloorToBucket(point.Timestamp, targetPeriod))
            .Select(group => new TimeSeriesPoint<int>(group.Key, group.Sum(point => point.Value)));
        var actual = TimeSeriesAggregation.Sum(series, targetPeriod);

        actual.AlignMode.Should().Be(AlignMode.Strict);
        actual.GetPoints().Should().Equal(expected);
    }

    [Fact]
    public void Aggregate_HourToDay_Max_ShouldWork()
    {
        var start = new DateTimeOffset(2024, 2, 1, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<decimal>.Create(Period.Hour);
        for (var i = 0; i < 24; i++)
            series[start.AddHours(i)] = i + 0.5m;

        var max = TimeSeriesAggregation.Max(series, Period.Day);

        max.Count.Should().Be(1);
        max[start].Should().Be(23.5m);
    }
}
