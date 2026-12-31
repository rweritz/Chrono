using FluentAssertions;

namespace Aion.Test;

public class TimeSeriesMathTest
{
    [Fact]
    public void FormulaScratchStorage_ShouldReuseOutputWithoutStalePointsOrInputAliasing()
    {
        var t = DateTimeOffset.UnixEpoch;
        var left = new SortedArrayStorage<double>();
        var right = new SortedArrayStorage<double>();
        var output = new SortedArrayStorage<double>();
        left.Set(t, 3);
        left.Set(t.AddHours(1), 6);
        right.Set(t, 2);

        SortedArrayMath.Add(left, right, MissingValuePolicy.UnionWithZero, output).Should().BeSameAs(output);
        output.Values.ToArray().Should().Equal(5, 6);
        SortedArrayMath.Subtract(left, right, MissingValuePolicy.Intersection, output);
        output.Values.ToArray().Should().Equal(1);
        SortedArrayMath.Multiply(left, 2d, output);
        output.Values.ToArray().Should().Equal(6, 12);
        right.Clear();
        SortedArrayMath.Divide(left, right, MissingValuePolicy.Intersection, output);
        output.Count.Should().Be(0);

        Assert.Throws<ArgumentException>(() => SortedArrayMath.Add(left, right, MissingValuePolicy.Intersection, left));
        Assert.Throws<ArgumentException>(() => SortedArrayMath.Multiply(left, 2d, left));
        left.Values.ToArray().Should().Equal(3, 6);
    }

    [Fact]
    public void IrregularAlignedMultiply_ShouldHandleVectorTailsAndDecimalFallback()
    {
        var start = DateTimeOffset.UnixEpoch;
        var doubles = TimeSeries<double>.CreateIrregular();
        var decimals = TimeSeries<decimal>.CreateIrregular();
        for (var i = 0; i < 33; i++)
        {
            doubles[start.AddHours(i)] = i + 0.5;
            decimals[start.AddHours(i)] = i + 0.5m;
        }

        TimeSeriesMath.Multiply(doubles, doubles).GetUtcPoints().Select(point => point.Value)
            .Should().Equal(Enumerable.Range(0, 33).Select(i => (i + 0.5) * (i + 0.5)));
        TimeSeriesMath.Multiply(decimals, decimals).GetUtcPoints().Select(point => point.Value)
            .Should().Equal(Enumerable.Range(0, 33).Select(i => (i + 0.5m) * (i + 0.5m)));
    }

    [Fact]
    public void IrregularAlignedAddition_ShouldIncludeTheTailAndOwnItsKeys()
    {
        var start = DateTimeOffset.UnixEpoch;
        var left = TimeSeries<double>.CreateIrregular();
        var right = TimeSeries<double>.CreateIrregular();
        for (var i = 0; i < 33; i++)
        {
            left[start.AddHours(i)] = i;
            right[start.AddHours(i)] = i + 0.5;
        }

        var sum = TimeSeriesMath.Add(left, right, MissingValuePolicy.UnionWithZero);
        left.Remove(start);
        right.Remove(start.AddHours(1));

        sum.GetUtcPoints().Select(point => point.Value)
            .Should().Equal(Enumerable.Range(0, 33).Select(i => 2 * i + 0.5));
        sum[start].Should().Be(0.5);
        sum[start.AddHours(1)].Should().Be(2.5);
    }

    [Fact]
    public void DenseIntersection_ShouldUseOnlyOverlappingSlotsAcrossBitsetWords()
    {
        var start = DateTimeOffset.UnixEpoch;
        var left = TimeSeries<int>.Create(Granularity.Hour);
        var right = TimeSeries<int>.Create(Granularity.Hour);
        for (var i = 0; i < 67; i++)
        {
            left[start.AddHours(i)] = i;
            right[start.AddHours(i + 2)] = i + 1;
        }

        var product = TimeSeriesMath.Multiply(left, right);
        product.MinDate.Should().Be(start.AddHours(2));
        product.MaxDate.Should().Be(start.AddHours(66));
        product.Count.Should().Be(65);
        product.GetUtcPoints().Select(point => point.Value)
            .Should().Equal(Enumerable.Range(2, 65).Select(i => i * (i - 1)));

        var difference = TimeSeriesMath.Subtract(right, left);
        difference.GetUtcPoints().Select(point => point.Value).Should().Equal(Enumerable.Repeat(-1, 65));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void IrregularIntersection_ShouldExposeOnlyMatchesAndRemainIndependentlyWritable(int matches)
    {
        var start = DateTimeOffset.UnixEpoch;
        var left = TimeSeries<int>.CreateIrregular();
        var right = TimeSeries<int>.CreateIrregular();
        for (var i = 0; i < 4; i++)
        {
            left[start.AddHours(i)] = i;
            right[start.AddHours(i < matches ? i : i + 4)] = 10;
        }

        var sum = TimeSeriesMath.Add(left, right, MissingValuePolicy.Intersection);
        sum.Count.Should().Be(matches);
        sum.GetUtcPoints().Select(point => point.Value).Should().Equal(Enumerable.Range(10, matches));

        sum[start.AddHours(matches)] = 42;
        var scaled = TimeSeriesMath.Multiply(sum, 2);
        scaled[start.AddHours(-1)] = -1;
        scaled[start.AddHours(matches)] = 0;

        sum.MinDate.Should().Be(start);
        sum[start.AddHours(matches)].Should().Be(42);
        left[start].Should().Be(0);
        right.Count.Should().Be(4);
    }

    [Fact]
    public void Add_Subtract_Multiply_Divide_ShouldWorkWithIntersection()
    {
        var t0 = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.FromHours(1));
        var t1 = t0.AddMinutes(5);
        var t2 = t1.AddMinutes(5);

        var a = TimeSeries<double>.Create(Granularity.FiveMinutes);
        var b = TimeSeries<double>.Create(Granularity.FiveMinutes);

        a[t0] = 10;
        a[t1] = 20;
        b[t1] = 4;
        b[t2] = 8;

        var add = TimeSeriesMath.Add(a, b, MissingValuePolicy.Intersection);
        var sub = TimeSeriesMath.Subtract(a, b, MissingValuePolicy.Intersection);
        var mul = TimeSeriesMath.Multiply(a, b, MissingValuePolicy.Intersection);
        var div = TimeSeriesMath.Divide(a, b, MissingValuePolicy.Intersection);

        add.Count.Should().Be(1);
        add[t1].Should().Be(24);
        sub[t1].Should().Be(16);
        mul[t1].Should().Be(80);
        div[t1].Should().Be(5);
    }

    [Fact]
    public void UnionWithZero_ShouldIncludeAllKeys()
    {
        var t0 = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.FromHours(1));
        var t1 = t0.AddMinutes(5);

        var a = TimeSeries<int>.Create(Granularity.FiveMinutes);
        var b = TimeSeries<int>.Create(Granularity.FiveMinutes);

        a[t0] = 2;
        b[t1] = 3;

        var add = TimeSeriesMath.Add(a, b, MissingValuePolicy.UnionWithZero);

        add.Count.Should().Be(2);
        add[t0].Should().Be(2);
        add[t1].Should().Be(3);
    }

    [Fact]
    public void ScalarOperations_ShouldWork()
    {
        var t0 = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.FromHours(1));
        var t1 = t0.AddMinutes(5);

        var source = TimeSeries<decimal>.Create(Granularity.FiveMinutes);
        source[t0] = 2m;
        source[t1] = 8m;

        var multiplied = TimeSeriesMath.Multiply(source, 2m);
        var added = TimeSeriesMath.Add(source, 3m);
        var divided = TimeSeriesMath.Divide(source, 2m);

        multiplied[t0].Should().Be(4m);
        multiplied[t1].Should().Be(16m);
        added[t0].Should().Be(5m);
        divided[t1].Should().Be(4m);
    }

    [Fact]
    public void RegularSeries_BinaryAndScalarOperations_ShouldWork()
    {
        var start = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);

        var a = TimeSeries<double>.Create(Granularity.FiveMinutes);
        var b = TimeSeries<double>.Create(Granularity.FiveMinutes);

        a[start] = 1;
        a[start.AddMinutes(5)] = 2;
        b[start] = 10;
        b[start.AddMinutes(5)] = 20;

        var add = TimeSeriesMath.Add(a, b);
        var scaled = TimeSeriesMath.Multiply(a, 3d);

        add[start].Should().Be(11);
        add[start.AddMinutes(5)].Should().Be(22);
        scaled[start].Should().Be(3);
        scaled[start.AddMinutes(5)].Should().Be(6);
    }

    [Fact]
    public void ScalarMath_ShouldPreserveSparsePresenceWhenResultWindowsHaveExcessCapacity()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var gap = start.AddMinutes(5);
        var end = start.AddMinutes(10);

        var slots = TimeSeries<int>.Create(Granularity.FiveMinutes, capacity: 256);
        slots[start] = 2;
        slots[end] = 6;

        var product = TimeSeriesMath.Multiply(slots, 2);
        var sum = TimeSeriesMath.Add(slots, 4);

        product.GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 4),
            new TimeSeriesPoint<int>(end, 12));
        product.TryGetValue(gap, out _).Should().BeFalse();

        sum.GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 6),
            new TimeSeriesPoint<int>(end, 10));
        sum.TryGetValue(gap, out _).Should().BeFalse();
    }

    [Fact]
    public void DenseAdd_ShouldConstructACompleteResultAcrossPresenceWords()
    {
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var left = TimeSeries<int>.Create(Granularity.FiveMinutes, capacity: 130);
        var right = TimeSeries<int>.Create(Granularity.FiveMinutes, capacity: 130);

        for (var i = 0; i < 130; i++)
        {
            var timestamp = start.AddMinutes(i * 5);
            left[timestamp] = i;
            right[timestamp] = i * 2;
        }

        var result = TimeSeriesMath.Add(left, right);

        result.Count.Should().Be(130);
        result.GetUtcPoints().Should().HaveCount(130);
        result[start.AddMinutes(129 * 5)].Should().Be(129 * 3);
    }
}
