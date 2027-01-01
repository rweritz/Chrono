using FluentAssertions;

namespace Aion.Test;

public class TimeSeriesTest
{
    [Fact]
    public void Create_ShouldUsePerformanceByDefault()
    {
        var series = TimeSeries<int>.Create(Granularity.Hour, capacity: 1000);
        series.Profile.Should().Be(TimeSeriesProfile.Performance);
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
    public void AlignedTimestamps_ShouldRoundTrip(Granularity granularity)
    {
        var t1 = Aligned(granularity);
        var t2 = Next(granularity, t1);
        var series = TimeSeries<int>.Create(granularity);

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
    public void MisalignedTimestamps_ShouldThrow(Granularity granularity)
    {
        var series = TimeSeries<int>.Create(granularity);
        var misaligned = Misaligned(granularity);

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
    public void FloorTo_ShouldFloorOnSetGetAndRemove(Granularity granularity)
    {
        var aligned = Aligned(granularity);
        var misaligned = Misaligned(granularity);
        var series = TimeSeries<int>.Create(granularity);

        series[misaligned.FloorTo(granularity)] = 7;

        series[aligned].Should().Be(7);
        series[misaligned.FloorTo(granularity)].Should().Be(7);
        series.Remove(misaligned.FloorTo(granularity)).Should().BeTrue();
        series.Count.Should().Be(0);
    }

    [Theory]
    [MemberData(nameof(FlooredSegments))]
    public void FloorTo_SetSegment_ShouldFloorBoundariesBeforeWriting(
        Granularity granularity,
        DateTimeOffset startInclusive,
        DateTimeOffset endExclusive,
        DateTimeOffset[] expectedTimestamps)
    {
        var series = TimeSeries<int>.Create(granularity);

        series.SetSegment(startInclusive.FloorTo(granularity), endExclusive.FloorTo(granularity), 7);

        series.GetUtcPoints().Should().Equal(expectedTimestamps.Select(timestamp => new TimeSeriesPoint<int>(timestamp, 7)));
    }

    [Fact]
    public void BasicLifecycle_ShouldSupportClearAndEnumeration()
    {
        var granularity = Granularity.Month;
        var t1 = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var t2 = new DateTimeOffset(2024, 2, 1, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<decimal>.Create(granularity);
        series[t1] = 1.5m;
        series[t2] = 2.5m;

        var points = series.GetUtcPoints().ToArray();
        points.Length.Should().Be(2);
        points[0].Timestamp.Should().Be(t1);
        points[1].Timestamp.Should().Be(t2);

        series.Clear();
        series.Count.Should().Be(0);
        var read = () => _ = series.MinDate;
        read.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Remove_AtSlot64ShouldPreserveObservationsInSlots0Through63()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<decimal>.Create(Granularity.Hour, capacity: 64, profile: TimeSeriesProfile.Performance);

        series[start] = 10m;
        series[start.AddHours(63)] = 63m;

        series.Remove(start.AddHours(64)).Should().BeFalse();
        series.Count.Should().Be(2);
        series[start].Should().Be(10m);
        series[start.AddHours(63)].Should().Be(63m);
    }

    private static DateTimeOffset Aligned(Granularity granularity) =>
        granularity switch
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
            _ => throw new ArgumentOutOfRangeException(nameof(granularity), granularity, null)
        };

    private static DateTimeOffset Misaligned(Granularity granularity) =>
        granularity switch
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
            _ => throw new ArgumentOutOfRangeException(nameof(granularity), granularity, null)
        };

    private static DateTimeOffset Next(Granularity granularity, DateTimeOffset timestamp) =>
        granularity switch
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
            _ => throw new ArgumentOutOfRangeException(nameof(granularity), granularity, null)
        };

    public static TheoryData<Granularity, DateTimeOffset, DateTimeOffset, DateTimeOffset[]> FlooredSegments => new()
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
