using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class TimeSeriesTest
{
    [Fact]
    public void Create_ShouldUsePerformanceAndStrictAlignmentByDefault()
    {
        var series = TimeSeries<int>.Create(Granularity.Hour, capacity: 1000);
        series.Profile.Should().Be(TimeSeriesProfile.Performance);
        series.AlignMode.Should().Be(AlignMode.Strict);
        series.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(Granularity.FiveMinutes)]
    [InlineData(Granularity.QuaterHour)]
    [InlineData(Granularity.HalfHour)]
    [InlineData(Granularity.Hour)]
    [InlineData(Granularity.HalfDay)]
    [InlineData(Granularity.Day)]
    [InlineData(Granularity.Week)]
    [InlineData(Granularity.Month)]
    [InlineData(Granularity.QuaterYear)]
    [InlineData(Granularity.HalfYear)]
    [InlineData(Granularity.Year)]
    public void StrictMode_AlignedTimestamps_ShouldRoundTrip(Granularity period)
    {
        var t1 = Aligned(period);
        var t2 = Next(period, t1);
        var series = TimeSeries<int>.Create(period);

        series[t1] = 10;
        series[t2] = 20;

        series[t1].Should().Be(10);
        series[t2].Should().Be(20);
        series.Count.Should().Be(2);
        series.MinDate.Should().Be(t1);
        series.MaxDate.Should().Be(t2);
    }

    [Theory]
    [InlineData(Granularity.FiveMinutes)]
    [InlineData(Granularity.QuaterHour)]
    [InlineData(Granularity.HalfHour)]
    [InlineData(Granularity.Hour)]
    [InlineData(Granularity.HalfDay)]
    [InlineData(Granularity.Day)]
    [InlineData(Granularity.Week)]
    [InlineData(Granularity.Month)]
    [InlineData(Granularity.QuaterYear)]
    [InlineData(Granularity.HalfYear)]
    [InlineData(Granularity.Year)]
    public void StrictMode_MisalignedTimestamps_ShouldThrow(Granularity period)
    {
        var series = TimeSeries<int>.Create(period);
        var misaligned = Misaligned(period);

        var act = () => series[misaligned] = 1;

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(Granularity.FiveMinutes)]
    [InlineData(Granularity.Hour)]
    [InlineData(Granularity.Week)]
    [InlineData(Granularity.Month)]
    [InlineData(Granularity.QuaterYear)]
    [InlineData(Granularity.HalfYear)]
    [InlineData(Granularity.Year)]
    public void TruncateMode_ShouldFloorOnSetGetAndRemove(Granularity period)
    {
        var aligned = Aligned(period);
        var misaligned = Misaligned(period);
        var series = TimeSeries<int>.Create(period, new TimeSeriesOptions { AlignMode = AlignMode.Truncate });

        series[misaligned] = 7;

        series[aligned].Should().Be(7);
        series[misaligned].Should().Be(7);
        series.Remove(misaligned).Should().BeTrue();
        series.Count.Should().Be(0);
    }

    [Theory]
    [MemberData(nameof(TruncatedSegments))]
    public void TruncateMode_SetSegment_ShouldFloorBoundariesBeforeWriting(
        Granularity period,
        DateTimeOffset startInclusive,
        DateTimeOffset endExclusive,
        DateTimeOffset[] expectedTimestamps)
    {
        var series = TimeSeries<int>.Create(period, new TimeSeriesOptions { AlignMode = AlignMode.Truncate });

        series.SetSegment(startInclusive, endExclusive, 7);

        series.GetPoints().Should().Equal(expectedTimestamps.Select(timestamp => new TimeSeriesPoint<int>(timestamp, 7)));
    }

    [Fact]
    public void BasicLifecycle_ShouldSupportClearAndEnumeration()
    {
        var period = Granularity.Month;
        var t1 = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var t2 = new DateTimeOffset(2024, 2, 1, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<decimal>.Create(period);
        series[t1] = 1.5m;
        series[t2] = 2.5m;

        var points = series.GetPoints().ToArray();
        points.Length.Should().Be(2);
        points[0].Timestamp.Should().Be(t1);
        points[1].Timestamp.Should().Be(t2);

        series.Clear();
        series.Count.Should().Be(0);
        var read = () => _ = series.MinDate;
        read.Should().Throw<InvalidOperationException>();
    }

    private static DateTimeOffset Aligned(Granularity period) =>
        period switch
        {
            Granularity.FiveMinutes => new DateTimeOffset(2024, 1, 1, 10, 5, 0, TimeSpan.Zero),
            Granularity.QuaterHour => new DateTimeOffset(2024, 1, 1, 10, 15, 0, TimeSpan.Zero),
            Granularity.HalfHour => new DateTimeOffset(2024, 1, 1, 10, 30, 0, TimeSpan.Zero),
            Granularity.Hour => new DateTimeOffset(2024, 1, 1, 10, 0, 0, TimeSpan.Zero),
            Granularity.HalfDay => new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero),
            Granularity.Day => new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero),
            Granularity.Week => new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Granularity.Month => new DateTimeOffset(2024, 2, 1, 0, 0, 0, TimeSpan.Zero),
            Granularity.QuaterYear => new DateTimeOffset(2024, 4, 1, 0, 0, 0, TimeSpan.Zero),
            Granularity.HalfYear => new DateTimeOffset(2024, 7, 1, 0, 0, 0, TimeSpan.Zero),
            Granularity.Year => new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
            _ => throw new ArgumentOutOfRangeException(nameof(period), period, null)
        };

    private static DateTimeOffset Misaligned(Granularity period) =>
        period switch
        {
            Granularity.FiveMinutes => new DateTimeOffset(2024, 1, 1, 10, 7, 1, TimeSpan.Zero),
            Granularity.QuaterHour => new DateTimeOffset(2024, 1, 1, 10, 16, 1, TimeSpan.Zero),
            Granularity.HalfHour => new DateTimeOffset(2024, 1, 1, 10, 31, 1, TimeSpan.Zero),
            Granularity.Hour => new DateTimeOffset(2024, 1, 1, 10, 1, 1, TimeSpan.Zero),
            Granularity.HalfDay => new DateTimeOffset(2024, 1, 1, 1, 1, 1, TimeSpan.Zero),
            Granularity.Day => new DateTimeOffset(2024, 1, 2, 1, 1, 1, TimeSpan.Zero),
            Granularity.Week => new DateTimeOffset(2024, 1, 2, 1, 1, 1, TimeSpan.Zero),
            Granularity.Month => new DateTimeOffset(2024, 2, 2, 1, 1, 1, TimeSpan.Zero),
            Granularity.QuaterYear => new DateTimeOffset(2024, 5, 2, 1, 1, 1, TimeSpan.Zero),
            Granularity.HalfYear => new DateTimeOffset(2024, 8, 2, 1, 1, 1, TimeSpan.Zero),
            Granularity.Year => new DateTimeOffset(2024, 2, 2, 1, 1, 1, TimeSpan.Zero),
            _ => throw new ArgumentOutOfRangeException(nameof(period), period, null)
        };

    private static DateTimeOffset Next(Granularity period, DateTimeOffset timestamp) =>
        period switch
        {
            Granularity.FiveMinutes => timestamp.AddMinutes(5),
            Granularity.QuaterHour => timestamp.AddMinutes(15),
            Granularity.HalfHour => timestamp.AddMinutes(30),
            Granularity.Hour => timestamp.AddHours(1),
            Granularity.HalfDay => timestamp.AddHours(12),
            Granularity.Day => timestamp.AddDays(1),
            Granularity.Week => timestamp.AddDays(7),
            Granularity.Month => timestamp.AddMonths(1),
            Granularity.QuaterYear => timestamp.AddMonths(3),
            Granularity.HalfYear => timestamp.AddMonths(6),
            Granularity.Year => timestamp.AddYears(1),
            _ => throw new ArgumentOutOfRangeException(nameof(period), period, null)
        };

    public static TheoryData<Granularity, DateTimeOffset, DateTimeOffset, DateTimeOffset[]> TruncatedSegments => new()
    {
        {
            Granularity.FiveMinutes,
            new DateTimeOffset(2024, 1, 1, 10, 7, 0, TimeSpan.Zero),
            new DateTimeOffset(2024, 1, 1, 10, 22, 0, TimeSpan.Zero),
            [
                new DateTimeOffset(2024, 1, 1, 10, 5, 0, TimeSpan.Zero),
                new DateTimeOffset(2024, 1, 1, 10, 10, 0, TimeSpan.Zero),
                new DateTimeOffset(2024, 1, 1, 10, 15, 0, TimeSpan.Zero)
            ]
        },
        {
            Granularity.Month,
            new DateTimeOffset(2024, 2, 12, 10, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2024, 5, 20, 10, 0, 0, TimeSpan.Zero),
            [
                new DateTimeOffset(2024, 2, 1, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2024, 3, 1, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2024, 4, 1, 0, 0, 0, TimeSpan.Zero)
            ]
        }
    };
}
