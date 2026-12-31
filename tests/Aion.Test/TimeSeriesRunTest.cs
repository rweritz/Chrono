using FluentAssertions;

namespace Aion.Test;

public class TimeSeriesRunTest
{
    private static DateTimeOffset Hour(int index) => DateTimeOffset.UnixEpoch.AddHours(index);

    [Theory]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void PackedRuns_ShouldStopAtGapsAndChangesAfterScalarArithmetic(TimeSeriesProfile profile)
    {
        var series = TimeSeries<int>.Create(Granularity.Hour, profile);
        series.SetSegment(Hour(0), Hour(63), 1);
        series.Remove(Hour(35));
        series.SetSegment(Hour(63), Hour(72), 2);
        series.Optimize();

        var scaled = series * 2;
        scaled.Optimize();
        scaled.GetRuns().Should().Equal(
            new TimeSeriesRun<int>(Hour(0), Hour(35), 2),
            new TimeSeriesRun<int>(Hour(36), Hour(63), 2),
            new TimeSeriesRun<int>(Hour(63), Hour(72), 4));
        var zero = scaled * 0;
        zero.Optimize();
        zero.GetRuns().Should().Equal(
            new TimeSeriesRun<int>(Hour(0), Hour(35), 0),
            new TimeSeriesRun<int>(Hour(36), Hour(72), 0));
        zero.GetStatistics().RunLengthBlocks.Should().Be(0);
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void InvalidSegmentRemoval_ShouldLeaveAllObservationsUntouched(TimeSeriesProfile profile)
    {
        var series = TimeSeries<int>.Create(Granularity.Hour, profile);
        series.SetSegment(Hour(-1), Hour(2), 8);
        Assert.Throws<ArgumentOutOfRangeException>(() => series.RemoveSegment(Hour(1), Hour(0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => series.RemoveSegment(Hour(0), Hour(0)));
        Assert.Throws<ArgumentException>(() => series.RemoveSegment(Hour(0), Hour(1).AddTicks(1)));
        series.GetRuns().Should().Equal(new TimeSeriesRun<int>(Hour(-1), Hour(2), 8));
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void AdjacentSegments_ShouldCoalesceAcrossBlocksWithoutBridgingGaps(TimeSeriesProfile profile)
    {
        var series = TimeSeries<int>.Create(Granularity.Hour, profile);
        series.SetSegment(Hour(0), Hour(1025), 3);
        series.SetSegment(Hour(-1025), Hour(0), 3);
        series.SetSegment(Hour(1026), Hour(1030), 3);
        series.Optimize();

        series.Count.Should().Be(2054);
        series.TryGetValue(Hour(-1026), out _).Should().BeFalse();
        series.TryGetValue(Hour(1025), out _).Should().BeFalse();
        series.TryGetValue(Hour(1030), out _).Should().BeFalse();
        series.GetRuns().Should().Equal(
            new TimeSeriesRun<int>(Hour(-1025), Hour(1025), 3),
            new TimeSeriesRun<int>(Hour(1026), Hour(1030), 3));

        series[Hour(1025)] = 3;
        series.GetRuns().Should().Equal(new TimeSeriesRun<int>(Hour(-1025), Hour(1030), 3));
        series.Clear();
        series.GetRuns().Should().BeEmpty();
        series.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void OverlappingSegmentsAndPointEdits_ShouldPreserveTheTrailingRun(TimeSeriesProfile profile)
    {
        var series = TimeSeries<int>.Create(Granularity.Hour, profile);
        series.SetSegment(Hour(0), Hour(8), 4);
        series.SetSegment(Hour(-3), Hour(5), 1);
        series[Hour(1)] = 0;
        series.GetRuns().Should().Equal(
            new TimeSeriesRun<int>(Hour(-3), Hour(1), 1),
            new TimeSeriesRun<int>(Hour(1), Hour(2), 0),
            new TimeSeriesRun<int>(Hour(2), Hour(5), 1),
            new TimeSeriesRun<int>(Hour(5), Hour(8), 4));

        series.RemoveSegment(Hour(0), Hour(6));
        series.Optimize();
        series.Count.Should().Be(5);
        series.GetRuns().Should().Equal(
            new TimeSeriesRun<int>(Hour(-3), Hour(0), 1),
            new TimeSeriesRun<int>(Hour(6), Hour(8), 4));
        series.RemoveSegment(Hour(-10), Hour(7));
        series.MinDate.Should().Be(Hour(7));
        series.MaxDate.Should().Be(Hour(7));
        series.RemoveSegment(Hour(7), Hour(10));
        series.GetPoints().Should().BeEmpty();
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void CalendarRuns_ShouldUseUtcMonthBoundariesForFlooredSegments(TimeSeriesProfile profile)
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<decimal>.Create(Granularity.Month,
            new TimeSeriesOptions { Profile = profile });
        series.SetSegment(start.AddDays(2).FloorTo(Granularity.Month), start.AddMonths(4).AddHours(1).FloorTo(Granularity.Month), 1.5m);
        series.RemoveSegment(start.AddMonths(1).AddDays(12).FloorTo(Granularity.Month), start.AddMonths(2).AddHours(6).FloorTo(Granularity.Month));

        series.GetRuns().Should().Equal(
            new TimeSeriesRun<decimal>(start, start.AddMonths(1), 1.5m),
            new TimeSeriesRun<decimal>(start.AddMonths(2), start.AddMonths(4), 1.5m));
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void AdjacentRuns_ShouldRetainOppositeSignsOfZero(TimeSeriesProfile profile)
    {
        var series = TimeSeries<double>.Create(Granularity.Hour, profile);
        series.SetSegment(Hour(-1024), Hour(1024), 0d);
        series.SetSegment(Hour(-64), Hour(64), -0d);
        series.Optimize();
        var runs = series.GetRuns().ToArray();
        runs.Select(run => run.StartInclusive).Should().Equal(Hour(-1024), Hour(-64), Hour(64));
        runs.Select(run => BitConverter.DoubleToInt64Bits(run.Value)).Should().Equal(0L, long.MinValue, 0L);
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void FinalRepresentableSlot_ShouldHaveNoExclusiveDate(TimeSeriesProfile profile)
    {
        foreach (var granularity in Enum.GetValues<Granularity>().Where(p => p != Granularity.NonStandard))
        {
            var end = GranularityGrid.FloorToBucket(DateTimeOffset.MaxValue, granularity);
            var before = GranularityGrid.AddIntervals(end, granularity, -1);
            var series = TimeSeries<int>.Create(granularity, profile);
            series[before] = series[end] = 9;
            series.GetRuns().Should().Equal(new TimeSeriesRun<int>(before, null, 9));
            series.Remove(end);
            series.GetRuns().Should().Equal(new TimeSeriesRun<int>(before, end, 9));
        }
    }
}
