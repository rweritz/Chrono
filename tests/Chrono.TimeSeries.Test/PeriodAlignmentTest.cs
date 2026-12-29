using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class PeriodAlignmentTest
{
    [Fact]
    public void FixedPeriods_ShouldUseTheSameCanonicalUtcGridAcrossProfiles()
    {
        var canonical = new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var sameInstantWithOffset = new DateTimeOffset(2024, 1, 1, 14, 0, 0, TimeSpan.FromHours(2));
        var offGrid = canonical.AddMinutes(30);

        foreach (var series in CreateSeries(Granularity.Hour))
        {
            series[sameInstantWithOffset] = 7;

            series[canonical].Should().Be(7);
            series.GetPoints().Should().ContainSingle()
                .Which.Timestamp.Should().Be(canonical);
            FluentActions.Invoking(() => series[offGrid] = 9)
                .Should().Throw<ArgumentException>();
            FluentActions.Invoking(() => series.TryGetValue(offGrid, out _))
                .Should().Throw<ArgumentException>();
            FluentActions.Invoking(() => series.Remove(offGrid))
                .Should().Throw<ArgumentException>();
        }
    }

    [Fact]
    public void CalendarPeriods_ShouldUseUtcCalendarStartsAcrossProfiles()
    {
        var canonical = new DateTimeOffset(2024, 4, 1, 0, 0, 0, TimeSpan.Zero);
        var sameInstantWithOffset = new DateTimeOffset(2024, 4, 1, 2, 0, 0, TimeSpan.FromHours(2));
        var offGrid = canonical.AddDays(1);

        foreach (var series in CreateSeries(Granularity.QuaterYear))
        {
            series[sameInstantWithOffset] = 7;

            series[canonical].Should().Be(7);
            series.GetPoints().Should().ContainSingle()
                .Which.Timestamp.Should().Be(canonical);
            FluentActions.Invoking(() => series[offGrid] = 9)
                .Should().Throw<ArgumentException>();
        }
    }

    [Fact]
    public void WeeklyPeriods_ShouldUseMondayUtcAcrossProfiles()
    {
        var monday = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var sameInstantWithOffset = new DateTimeOffset(2024, 1, 1, 1, 0, 0, TimeSpan.FromHours(1));
        var sunday = monday.AddDays(-1);

        foreach (var series in CreateSeries(Granularity.Week))
        {
            series[sameInstantWithOffset] = 7;

            series[monday].Should().Be(7);
            series.GetPoints().Should().ContainSingle()
                .Which.Timestamp.Should().Be(monday);
            FluentActions.Invoking(() => series[sunday] = 9)
                .Should().Throw<ArgumentException>();
        }
    }

    [Fact]
    public void WeeklyPeriods_ShouldRoundTripAndTruncateBeforeTheEpoch()
    {
        var mondayBeforeEpoch = new DateTimeOffset(1969, 12, 29, 0, 0, 0, TimeSpan.Zero);
        var sundayBeforeEpoch = new DateTimeOffset(1970, 1, 4, 23, 59, 59, TimeSpan.Zero);
        var strict = TimeSeries<int>.Create(Granularity.Week);
        var truncate = TimeSeries<int>.Create(Granularity.Week, new TimeSeriesOptions { AlignMode = AlignMode.Truncate });

        strict[mondayBeforeEpoch] = 3;
        truncate[sundayBeforeEpoch] = 5;

        strict.GetPoints().Should().ContainSingle()
            .Which.Timestamp.Should().Be(mondayBeforeEpoch);
        truncate.GetPoints().Should().ContainSingle()
            .Which.Timestamp.Should().Be(mondayBeforeEpoch);
    }

    [Fact]
    public void CalendarPeriods_ShouldRoundTripAndTruncateBeforeTheEpoch()
    {
        var quarterBeforeEpoch = new DateTimeOffset(1969, 10, 1, 0, 0, 0, TimeSpan.Zero);
        var timestampBeforeEpoch = new DateTimeOffset(1969, 12, 31, 23, 59, 59, TimeSpan.Zero);
        var strict = TimeSeries<int>.Create(Granularity.QuaterYear);
        var truncate = TimeSeries<int>.Create(Granularity.QuaterYear, new TimeSeriesOptions { AlignMode = AlignMode.Truncate });

        strict[quarterBeforeEpoch] = 3;
        truncate[timestampBeforeEpoch] = 5;

        strict.GetPoints().Should().ContainSingle()
            .Which.Timestamp.Should().Be(quarterBeforeEpoch);
        truncate.GetPoints().Should().ContainSingle()
            .Which.Timestamp.Should().Be(quarterBeforeEpoch);
    }

    [Fact]
    public void StrictProfiles_ShouldRejectOffGridSegmentBoundaries()
    {
        var canonical = new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var offGrid = canonical.AddMinutes(30);

        foreach (var series in CreateSeries(Granularity.Hour))
        {
            FluentActions.Invoking(() => series.SetSegment(offGrid, canonical.AddHours(2), 7))
                .Should().Throw<ArgumentException>();
            series.GetPoints().Should().BeEmpty();
        }
    }

    [Fact]
    public void FixedToWeeklyAggregation_ShouldFormMondayUtcBucketsAcrossProfiles()
    {
        var wednesday = new DateTimeOffset(2024, 1, 3, 12, 0, 0, TimeSpan.Zero);
        var monday = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

        foreach (var series in CreateSeries(Granularity.Hour))
        {
            series[wednesday] = 1;
            TimeSeriesAggregation.Sum(series, Granularity.Week).GetPoints().Should().ContainSingle()
                .Which.Timestamp.Should().Be(monday);
        }
    }

    [Fact]
    public void FirstWrite_ShouldRejectAnUnalignedTimestamp()
    {
        var legacyReference = new DateTimeOffset(2024, 1, 1, 0, 2, 3, TimeSpan.Zero);
        var series = TimeSeries<int>.Create(Granularity.FiveMinutes);

        FluentActions.Invoking(() => series[legacyReference] = 1)
            .Should().Throw<ArgumentException>();

        series.Count.Should().Be(0);
    }

    [Fact]
    public void NonStandard_ShouldContinueToAcceptArbitraryTimestamps()
    {
        var first = new DateTimeOffset(2024, 1, 1, 0, 2, 3, 4, TimeSpan.FromHours(1));
        var second = new DateTimeOffset(2024, 2, 3, 7, 11, 13, 17, TimeSpan.FromHours(-3));
        var series = TimeSeries<int>.Create(Granularity.NonStandard);

        series[first] = 1;
        series[second] = 2;

        series[first].Should().Be(1);
        series[second].Should().Be(2);
        series.Count.Should().Be(2);
    }

    [Fact]
    public void PeriodConverter_ShouldNoLongerBePubliclyExposed()
    {
        typeof(Granularity).Assembly.GetType("Chrono.TimeSeries.PeriodConverter")
            .Should().BeNull();
    }

    private static IEnumerable<TimeSeries<int>> CreateSeries(Granularity period) =>
        Enum.GetValues<TimeSeriesProfile>().Select(profile => TimeSeries<int>.Create(period, profile));
}
