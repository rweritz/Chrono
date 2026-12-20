using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class StorageArithmeticTest
{
    private static DateTimeOffset Hour(int index) => DateTimeOffset.UnixEpoch.AddHours(index);

    [Theory]
    [InlineData(-65)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(129)]
    [InlineData(300)]
    public void ShiftedWindows_ShouldMatchExplicitPointsAcrossWordBoundaries(int shift)
    {
        var left = new FixedSlotTimeSeries<int>(Period.Hour, 512);
        var right = new FixedSlotTimeSeries<int>(Period.Hour, 512);
        // Grow left first, then extend through several words within reserved capacity.
        left[Hour(1)] = 0;
        for (var i = 0; i <= 192; i++)
        {
            if (i % 3 == 0 || i % 64 == 63)
                left[Hour(i)] = i + 1;
            if (i % 4 == 0 || i % 64 == 63)
                right[Hour(i + shift)] = 2 * i;
        }
        left.Remove(Hour(63));
        right.Remove(Hour(128 + shift));

        var a = left.GetPoints().ToDictionary(p => p.Timestamp, p => p.Value);
        var b = right.GetPoints().ToDictionary(p => p.Timestamp, p => p.Value);
        var union = TimeSeriesMath.Subtract(left, right, MissingValuePolicy.UnionWithZero);
        var intersection = TimeSeriesMath.Multiply(left, right);

        union.GetPoints().Should().Equal(a.Keys.Union(b.Keys).Order().Select(t =>
            new TimeSeriesPoint<int>(t, a.GetValueOrDefault(t) - b.GetValueOrDefault(t))));
        union.ExplicitPointCount.Should().Be(a.Keys.Union(b.Keys).Count());
        intersection.GetPoints().Should().Equal(a.Keys.Intersect(b.Keys).Order().Select(t =>
            new TimeSeriesPoint<int>(t, a[t] * b[t])));
        intersection.ExplicitPointCount.Should().Be(a.Keys.Intersect(b.Keys).Count());
        TimeSeriesMath.Add(left, left, MissingValuePolicy.Throw).GetPoints().Should()
            .Equal(a.Select(p => new TimeSeriesPoint<int>(p.Key, 2 * p.Value)));
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(left, right, MissingValuePolicy.Throw));
    }

    [Fact]
    public void Stepwise_ShouldMergeSimultaneousChangesAndPreserveLastSlot()
    {
        var a = new StepwiseTimeSeries<int>(Period.Hour, Hour(-10), Hour(100), 3);
        var b = new StepwiseTimeSeries<int>(Period.Hour, Hour(0), Hour(100), 2);
        a.SetSegment(Hour(-5), Hour(50), 7);
        b.SetSegment(Hour(0), Hour(50), 6);
        b[Hour(100)] = 9;

        var result = TimeSeriesMath.Subtract(a, b);
        result.GetChangePoints().Should().Equal(
            new TimeSeriesPoint<int>(Hour(0), 1),
            new TimeSeriesPoint<int>(Hour(100), -6));
        result[Hour(99)].Should().Be(1);
        TimeSeriesMath.Multiply(result, 0).GetChangePoints().Should().Equal(
            new TimeSeriesPoint<int>(Hour(0), 0),
            new TimeSeriesPoint<int>(Hour(100), 0));
        result.Clear();
        result[Hour(100)].Should().Be(1);
        b[Hour(100)].Should().Be(9);
    }

    [Fact]
    public void StepwiseUnion_ShouldSwitchToZeroAfterTheInclusiveEnd()
    {
        var start = DateTimeOffset.UnixEpoch;
        var a = new StepwiseTimeSeries<int>(Period.Month, start, start.AddMonths(2), 3);
        var b = new StepwiseTimeSeries<int>(Period.Month, start.AddMonths(3), start.AddMonths(3), 5);
        var result = TimeSeriesMath.Subtract(b, a, MissingValuePolicy.UnionWithZero);

        result.GetChangePoints().Should().Equal(
            new TimeSeriesPoint<int>(start, -3),
            new TimeSeriesPoint<int>(start.AddMonths(3), 5));
        TimeSeriesMath.Add(b, b).ChangePointCount.Should().Be(1);
    }

    [Fact]
    public void SlotSpecialization_ShouldPreserveGapsAndReturnIndependentStorage()
    {
        var a = new DynamicSlotTimeSeries<int>(Period.Hour, AlignMode.Truncate);
        var b = new DynamicSlotTimeSeries<int>(Period.Hour);
        a[Hour(-2)] = 12;
        a[Hour(70)] = 27;
        b[Hour(-2)] = 2;
        b[Hour(70)] = 3;

        TimeSeriesMath.TryDivideAsFixedSlotTimeSeries(a, b, out var result).Should().BeTrue();
        result!.GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(Hour(-2), 6),
            new TimeSeriesPoint<int>(Hour(70), 9));
        result[Hour(70)] = 0;
        a[Hour(70)].Should().Be(27);
        b[Hour(70)] = 0;
        Assert.Throws<DivideByZeroException>(() => TimeSeriesMath.Divide(a, b));
    }

    [Fact]
    public void SparseThrow_ShouldRejectUnmatchedTrailingPoints()
    {
        var sorted = new SortedArrayTimeSeries<int>(Period.Hour);
        var shorter = new SortedArrayTimeSeries<int>(Period.Hour);
        var slots = new FixedSlotTimeSeries<int>(Period.Hour);
        sorted[Hour(0)] = shorter[Hour(0)] = slots[Hour(0)] = 1;
        sorted[Hour(1)] = 2;
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(sorted, shorter, MissingValuePolicy.Throw));
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(slots, sorted, MissingValuePolicy.Throw));
    }

    [Theory]
    [InlineData(Period.Week)]
    [InlineData(Period.Month)]
    public void InterfaceArithmetic_ShouldWriteSortedKeysOnTheCorrectGrid(Period period)
    {
        ISparseTimeSeries<int> a = period == Period.Week
            ? new FixedSlotTimeSeries<int>(period, 256)
            : new DynamicSlotTimeSeries<int>(period, capacity: 256);
        ISparseTimeSeries<int> b = period == Period.Week
            ? new FixedSlotTimeSeries<int>(period)
            : new DynamicSlotTimeSeries<int>(period);
        var start = new DateTimeOffset(1968, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var times = Enumerable.Range(0, 67).Select(i =>
            period == Period.Week ? start.AddDays(i * 7) : start.AddMonths(i)).ToArray();
        for (var i = 0; i < times.Length; i++)
        {
            a[times[i]] = i + 2;
            b[times[i]] = 1;
        }

        var result = TimeSeriesMath.Subtract(a, b, MissingValuePolicy.Throw);
        result.Should().BeOfType<SortedArrayTimeSeries<int>>();
        result.GetPoints().Should().Equal(times.Select((time, i) => new TimeSeriesPoint<int>(time, i + 1)));
    }

    [Fact]
    public void EmptyAndClearedWindows_ShouldContributeOnlyZeroInUnion()
    {
        var a = new FixedSlotTimeSeries<int>(Period.Hour);
        var b = new FixedSlotTimeSeries<int>(Period.Hour);
        b[Hour(-50)] = 2;
        b[Hour(73)] = 5;
        var expected = new[] { new TimeSeriesPoint<int>(Hour(-50), -2), new TimeSeriesPoint<int>(Hour(73), -5) };
        TimeSeriesMath.Subtract(a, b, MissingValuePolicy.UnionWithZero).GetPoints().Should().Equal(expected);
        a[Hour(-100)] = 9;
        a.Clear();
        TimeSeriesMath.Subtract(a, b, MissingValuePolicy.UnionWithZero).GetPoints().Should().Equal(expected);
        TimeSeriesMath.Add(a, b).ExplicitPointCount.Should().Be(0);
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(a, b, MissingValuePolicy.Throw));
    }

    [Fact]
    public void DenseOperations_ShouldHandleOffsetsAndVectorTails()
    {
        var left = new FixedSlotTimeSeries<double>(Period.Hour);
        var right = new FixedSlotTimeSeries<double>(Period.Hour);
        left[Hour(-1)] = 2;
        for (var i = 0; i < 67; i++)
        {
            left[Hour(i)] = i + 3;
            right[Hour(i)] = i + 1;
        }

        var quotient = TimeSeriesMath.Divide(left, right);
        var difference = TimeSeriesMath.Subtract(left, right);
        var scaled = TimeSeriesMath.Divide(TimeSeriesMath.Add(left, 1d), 2d);
        for (var i = 0; i < 67; i++)
        {
            quotient[Hour(i)].Should().Be((i + 3d) / (i + 1));
            difference[Hour(i)].Should().Be(2);
            scaled[Hour(i)].Should().Be((i + 4d) / 2);
        }
    }
}
