using Chrono.TimeSeries.Prototypes;
using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class SlotPrototypeTest
{
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;

    [Fact]
    public void FixedGrid_ShouldRequirePositiveDurationsAndCheckOverflow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FixedGrid(TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FixedGrid(TimeSpan.FromTicks(-1)));
        var grid = new FixedGrid(TimeSpan.FromSeconds(30));
        Assert.Throws<OverflowException>(() => grid.At(long.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.Step(DateTimeOffset.MinValue, -1));
        Assert.Throws<ArgumentException>(() => grid.Slot(Epoch.AddTicks(-1)));
        grid.Floor(Epoch.AddTicks(-1)).Should().Be(Epoch.AddSeconds(-30));
        grid.Step(Epoch, -2).Should().Be(Epoch.AddMinutes(-1));
        Assert.Throws<NotSupportedException>(() => FixedGrid.FromPeriod(Period.Month));
        Assert.Throws<NotSupportedException>(() => FixedGrid.FromPeriod(Period.NonStandard));
    }

    [Fact]
    public void GridCompatibility_ShouldCompareDurationAndUtcPhase()
    {
        var hour = FixedGrid.FromPeriod(Period.Hour);
        hour.EquivalentTo(new FixedGrid(TimeSpan.FromMinutes(60),
            Epoch.AddHours(-2).ToOffset(TimeSpan.FromMinutes(30)))).Should().BeTrue();
        hour.EquivalentTo(new FixedGrid(TimeSpan.FromMinutes(90))).Should().BeFalse();
        hour.EquivalentTo(new FixedGrid(TimeSpan.FromHours(1), Epoch.AddMinutes(15))).Should().BeFalse();
        var week = FixedGrid.FromPeriod(Period.Week);
        week.EquivalentTo(new FixedGrid(TimeSpan.FromDays(7))).Should().BeFalse();
        week.Floor(Epoch).Should().Be(Epoch.AddDays(-3));
        week.Floor(Epoch.AddDays(4)).Should().Be(Epoch.AddDays(4));
    }

    [Theory]
    [InlineData(60, 0, true)]
    [InlineData(10, 0, true)]
    [InlineData(10, 15, false)]
    [InlineData(7, 0, false)]
    [InlineData(90, 0, false)]
    public void Sum_ShouldMatchTimestampGrouping(int minutes, int shift, bool canGroup)
    {
        var grid = new FixedGrid(TimeSpan.FromMinutes(minutes), Epoch.AddMinutes(shift));
        var target = FixedGrid.FromPeriod(Period.Hour);
        grid.TryGroup(target, out _, out _).Should().Be(canGroup);
        var slots = new FixedSlots(grid);
        var reference = new SortedArrayTimeSeries<double>(Period.NonStandard);
        foreach (var i in Enumerable.Range(-50, 100).Where(i => i % 4 != 1))
        {
            var time = Epoch.AddMinutes(shift + i * minutes);
            reference[time] = i;
            slots.Set(time, i);
            slots.TryGetValue(time, out var value).Should().BeTrue();
            value.Should().Be(i);
        }

        slots.Sum(target).GetPoints().Select(p => new TimeSeriesPoint<double>(target.At(p.Slot), p.Value))
            .Should().Equal(TimeSeriesAggregation.Sum(reference, Period.Hour).GetPoints());
    }

    [Theory]
    [InlineData(64)]
    [InlineData(512)]
    public void ChunkedSlots_ShouldPreserveSparsePointsAndReclaimEmptyChunks(int size)
    {
        var chunks = new ChunkedSlots(size);
        var other = new ChunkedSlots(size);
        var left = new SortedArrayTimeSeries<double>(Period.FiveMinutes);
        var right = new SortedArrayTimeSeries<double>(Period.FiveMinutes);
        foreach (var i in new[] { size, -1, 0, -size, size - 1, -size - 1, 105120, -105120, -1 })
        {
            var time = Epoch.AddMinutes(5 * i);
            chunks.Set(time, i);
            left[time] = i;
            other.Set(time.AddMinutes(5), 3);
            right[time.AddMinutes(5)] = 3;
        }

        chunks.ChunkCount.Should().Be(6);
        chunks.TryGetValue(Epoch, out var zero).Should().BeTrue();
        zero.Should().Be(0);
        chunks.TryGetValue(Epoch.AddMinutes(5), out _).Should().BeFalse();
        chunks.GetPoints().Should().Equal(left.GetPoints());
        chunks.AddIntersection(other).GetPoints().Should().Equal(TimeSeriesMath.Add(left, right).GetPoints());

        foreach (var point in left.GetPoints())
        {
            chunks.Remove(point.Timestamp).Should().BeTrue();
            chunks.Remove(point.Timestamp).Should().BeFalse();
            chunks.TryGetValue(point.Timestamp, out _).Should().BeFalse();
        }
        chunks.ChunkCount.Should().Be(0);
        chunks.GetPoints().Should().BeEmpty();
    }
}
