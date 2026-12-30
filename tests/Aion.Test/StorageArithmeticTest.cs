using FluentAssertions;

namespace Aion.Test;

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
        var left = TimeSeries<int>.Create(Granularity.Hour, capacity: 512);
        var right = TimeSeries<int>.Create(Granularity.Hour, capacity: 512);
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
        union.Count.Should().Be(a.Keys.Union(b.Keys).Count());
        intersection.GetPoints().Should().Equal(a.Keys.Intersect(b.Keys).Order().Select(t =>
            new TimeSeriesPoint<int>(t, a[t] * b[t])));
        intersection.Count.Should().Be(a.Keys.Intersect(b.Keys).Count());
        TimeSeriesMath.Add(left, left, MissingValuePolicy.Throw).GetPoints().Should()
            .Equal(a.Select(p => new TimeSeriesPoint<int>(p.Key, 2 * p.Value)));
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(left, right, MissingValuePolicy.Throw));
    }

    [Fact]
    public void Division_ShouldPreserveGapsAndReturnIndependentStorage()
    {
        var a = TimeSeries<int>.Create(Granularity.Hour, new TimeSeriesOptions { AlignMode = AlignMode.Truncate });
        var b = TimeSeries<int>.Create(Granularity.Hour);
        a[Hour(-2)] = 12;
        a[Hour(70)] = 27;
        b[Hour(-2)] = 2;
        b[Hour(70)] = 3;

        var result = TimeSeriesMath.Divide(a, b);
        result.AlignMode.Should().Be(AlignMode.Strict);
        result.GetPoints().Should().Equal(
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
        var compact = TimeSeries<int>.Create(Granularity.Hour, TimeSeriesProfile.MemoryEfficient);
        var shorter = TimeSeries<int>.Create(Granularity.Hour, TimeSeriesProfile.MemoryEfficient);
        var slots = TimeSeries<int>.Create(Granularity.Hour);
        compact[Hour(0)] = shorter[Hour(0)] = slots[Hour(0)] = 1;
        compact[Hour(1)] = 2;
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(compact, shorter, MissingValuePolicy.Throw));
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(slots, compact, MissingValuePolicy.Throw));
    }

    [Theory]
    [InlineData(Granularity.Week)]
    [InlineData(Granularity.Month)]
    public void MixedProfileArithmetic_ShouldWriteSortedKeysOnTheCorrectGrid(Granularity granularity)
    {
        var a = TimeSeries<int>.Create(granularity, TimeSeriesProfile.Balanced, capacity: 256);
        var b = TimeSeries<int>.Create(granularity);
        var start = new DateTimeOffset(1968, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var times = Enumerable.Range(0, 67).Select(i =>
            granularity == Granularity.Week ? start.AddDays(i * 7) : start.AddMonths(i)).ToArray();
        for (var i = 0; i < times.Length; i++)
        {
            a[times[i]] = i + 2;
            b[times[i]] = 1;
        }

        var result = TimeSeriesMath.Subtract(a, b, MissingValuePolicy.Throw);

        result.GetPoints().Should().Equal(times.Select((time, i) => new TimeSeriesPoint<int>(time, i + 1)));
    }

    [Fact]
    public void EmptyAndClearedWindows_ShouldContributeOnlyZeroInUnion()
    {
        var a = TimeSeries<int>.Create(Granularity.Hour);
        var b = TimeSeries<int>.Create(Granularity.Hour);
        b[Hour(-50)] = 2;
        b[Hour(73)] = 5;
        var expected = new[] { new TimeSeriesPoint<int>(Hour(-50), -2), new TimeSeriesPoint<int>(Hour(73), -5) };
        TimeSeriesMath.Subtract(a, b, MissingValuePolicy.UnionWithZero).GetPoints().Should().Equal(expected);
        a[Hour(-100)] = 9;
        a.Clear();
        TimeSeriesMath.Subtract(a, b, MissingValuePolicy.UnionWithZero).GetPoints().Should().Equal(expected);
        TimeSeriesMath.Add(a, b).Count.Should().Be(0);
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(a, b, MissingValuePolicy.Throw));
    }

    [Fact]
    public void DenseOperations_ShouldHandleOffsetsAndVectorTails()
    {
        var left = TimeSeries<double>.Create(Granularity.Hour);
        var right = TimeSeries<double>.Create(Granularity.Hour);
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
