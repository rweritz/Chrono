using FluentAssertions;

namespace Aion.Test;

public class BalancedTimeSeriesTest
{
    private static DateTimeOffset At(int slot) => DateTimeOffset.UnixEpoch.AddMinutes(5L * slot);

    private static TimeSeries<double> Balanced() =>
        TimeSeries<double>.Create(Granularity.FiveMinutes, TimeSeriesProfile.Balanced);

    [Fact]
    public void ConstantBlocks_ShouldUseLessStorageKeepHolesAndReleaseEmptyBlocks()
    {
        var adaptive = Balanced();
        var contiguous = TimeSeries<double>.Create(Granularity.FiveMinutes);
        contiguous.Profile.Should().Be(TimeSeriesProfile.Performance);
        foreach (var series in new[] { adaptive, contiguous })
        {
            series.SetSegment(At(-512), At(512), 0);
            series.Remove(At(-1));
            series.Remove(At(0));
            series.Optimize();
        }

        var compressed = adaptive.GetStatistics();
        compressed.ConstantBlocks.Should().Be(16);
        compressed.BufferBytes.Should().BeLessThan(contiguous.GetStatistics().BufferBytes);
        adaptive.GetUtcPoints().Should().Equal(contiguous.GetUtcPoints());
        adaptive.TryGetValue(At(-1), out _).Should().BeFalse();
        adaptive.TryGetValue(At(0), out _).Should().BeFalse();

        adaptive[At(-2)] = 9;
        adaptive[At(-3)].Should().Be(0);
        adaptive[At(-2)].Should().Be(9);
        adaptive[At(-2)] = 0;
        adaptive.Optimize();
        adaptive.GetStatistics().ConstantBlocks.Should().Be(16);
        for (var i = 1; i < 64; i++)
            adaptive.Remove(At(i)).Should().BeTrue();
        adaptive.GetStatistics().ConstantBlocks.Should().Be(15);
        adaptive.Count.Should().Be(959);
    }

    [Fact]
    public void Optimize_ShouldKeepMixedBlocksReadableAndWritable()
    {
        var actual = Balanced();
        var expected = TimeSeries<double>.Create(Granularity.FiveMinutes);
        foreach (var series in new[] { actual, expected })
        {
            series[At(-64)] = 1;
            series[At(-42)] = 2;
            series[At(-1)] = 3;
            for (var i = 0; i < 64; i++)
            {
                series[At(i)] = i < 32 ? 10 : 20;
                series[At(64 + i)] = i % 2;
                series[At(128 + i)] = i;
            }
        }
        actual.Optimize();
        var stats = actual.GetStatistics();
        stats.SparseBlocks.Should().Be(1);
        stats.RunLengthBlocks.Should().Be(1);
        stats.DictionaryBlocks.Should().Be(1);
        stats.DenseBlocks.Should().Be(1);
        actual.Optimize();
        actual.GetUtcPoints().Should().Equal(expected.GetUtcPoints());
        TimeSeriesMath.Add(actual, 3d).GetUtcPoints().Should().Equal(TimeSeriesMath.Add(expected, 3d).GetUtcPoints());
        TimeSeriesMath.Add(actual, expected).GetUtcPoints().Should().Equal(TimeSeriesMath.Add(expected, expected).GetUtcPoints());
        foreach (var i in new[] { -42, 31, 65, 191 })
        {
            actual[At(i)].Should().Be(expected[At(i)]);
            actual.Remove(At(i)).Should().BeTrue();
            actual.TryGetValue(At(i), out _).Should().BeFalse();
            expected[At(i)] = actual[At(i)] = 42;
        }
        actual.Optimize();
        actual.GetUtcPoints().Should().Equal(expected.GetUtcPoints());
    }

    [Fact]
    public void StrictMode_ShouldRejectInvalidSegmentsBeforeWriting()
    {
        var series = Balanced();
        Assert.Throws<ArgumentException>(() => series.SetSegment(At(-1), At(10).AddTicks(1), 7));
        Assert.Throws<ArgumentException>(() => series.SetSegment(At(0).AddSeconds(1), At(10), 7));
        Assert.Throws<ArgumentOutOfRangeException>(() => series.SetSegment(At(0), At(0), 7));
        Assert.Throws<ArgumentOutOfRangeException>(() => series.SetSegment(At(1), At(0), 7));
        series.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void EditsAcrossEpochAndBlockBoundaries_ShouldMatchContiguousStorage(TimeSeriesProfile profile)
    {
        var actual = TimeSeries<double>.Create(Granularity.FiveMinutes, profile);
        var expected = TimeSeries<double>.Create(Granularity.FiveMinutes);
        var random = new Random(5081);
        int[] boundaries = [-513, -512, -257, -256, -255, -65, -64, -1, 0, 1, 63, 64, 255, 256, 257, 511, 512];

        for (var i = 0; i < 500; i++)
        {
            var start = At(i % 2 == 0 ? random.Next(-600, 600) : boundaries[random.Next(boundaries.Length)]);
            var value = random.Next(-1, 2);
            switch (random.Next(5))
            {
                case 0:
                    var end = start.AddMinutes(5 * random.Next(1, 540));
                    expected.SetSegment(start, end, value);
                    actual.SetSegment(start, end, value);
                    break;
                case 1:
                    actual.Remove(start).Should().Be(expected.Remove(start));
                    break;
                case 2:
                    var limit = start.AddMinutes(5 * random.Next(1, 150));
                    for (var point = start; point < limit; point = point.AddMinutes(5))
                        expected.Remove(point);
                    actual.RemoveSegment(start, limit);
                    break;
                default:
                    expected[start] = actual[start] = value;
                    break;
            }

            actual.Count.Should().Be(expected.Count);
            actual.TryGetValue(start, out var a).Should().Be(expected.TryGetValue(start, out var b));
            a.Should().Be(b);
            if ((i + 1) % 25 != 0)
                continue;

            actual.Optimize();
            actual.MinDate.Should().Be(expected.MinDate);
            actual.MaxDate.Should().Be(expected.MaxDate);
            actual.GetUtcPoints().Should().Equal(expected.GetUtcPoints());
        }
    }

    [Fact]
    public void WideGaps_ShouldPreserveOnlyExplicitObservationsAndSupportClearAndReuse()
    {
        var series = Balanced();
        series[At(10_000_000)] = 0;
        series[At(-10_000_000)] = 0;
        series.Optimize();
        var storage = series.GetStatistics();
        storage.ConstantBlocks.Should().Be(2);
        storage.AllocatedBlocks.Should().Be(32, "only the two occupied 16-block pages should be allocated");
        series.GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<double>(At(-10_000_000), 0),
            new TimeSeriesPoint<double>(At(10_000_000), 0));
        series.TryGetValue(At(0), out var missing).Should().BeFalse();
        missing.Should().Be(0);
        Assert.Throws<KeyNotFoundException>(() => series[At(0)]);
        series.Remove(At(-10_000_000)).Should().BeTrue();
        series.Remove(At(-10_000_000)).Should().BeFalse();
        series.MinDate.Should().Be(At(10_000_000));
        series.GetStatistics().AllocatedBlocks.Should().BeLessThan(storage.AllocatedBlocks);

        series.Clear();
        series.Optimize();
        series.Count.Should().Be(0);
        series.GetStatistics().AllocatedBlocks.Should().Be(0);
        series.GetUtcPoints().Should().BeEmpty();
        Assert.Throws<InvalidOperationException>(() => series.MinDate);
        Assert.Throws<InvalidOperationException>(() => series.MaxDate);
        series[At(-1)] = 3;
        series.GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(At(-1), 3));
    }

    [Fact]
    public void Compression_ShouldPreserveSignedZeroAndNaNPayloads()
    {
        var series = Balanced();
        var nan1 = BitConverter.Int64BitsToDouble(0x7ff8_0000_0000_0001);
        var nan2 = BitConverter.Int64BitsToDouble(0x7ff8_0000_0000_0002);
        series.SetSegment(At(0), At(256), 0d);
        series.SetSegment(At(256), At(512), nan1);
        series[At(63)] = -0d;
        series.SetSegment(At(319), At(321), nan2);
        series.Optimize();

        BitConverter.DoubleToInt64Bits(series[At(62)]).Should().Be(0);
        BitConverter.DoubleToInt64Bits(series[At(63)]).Should().Be(long.MinValue);
        BitConverter.DoubleToInt64Bits(series[At(318)]).Should().Be(BitConverter.DoubleToInt64Bits(nan1));
        BitConverter.DoubleToInt64Bits(series[At(319)]).Should().Be(BitConverter.DoubleToInt64Bits(nan2));
    }

    [Fact]
    public void Compression_ShouldPreserveDecimalScale()
    {
        var series = TimeSeries<decimal>.Create(Granularity.FiveMinutes, TimeSeriesProfile.Balanced);
        series.SetSegment(At(-256), At(0), 1.0m);
        series[At(-1)] = 1.00m;
        series.Optimize();

        decimal.GetBits(series[At(-2)]).Should().Equal(decimal.GetBits(1.0m));
        decimal.GetBits(series[At(-1)]).Should().Equal(decimal.GetBits(1.00m));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Arithmetic_ShouldMatchContiguousStorageAcrossModesAndMissingValuePolicies(bool adaptiveRight)
    {
        var left = Balanced();
        var right = adaptiveRight ? Balanced() : TimeSeries<double>.Create(Granularity.FiveMinutes);
        var a = TimeSeries<double>.Create(Granularity.FiveMinutes);
        var b = TimeSeries<double>.Create(Granularity.FiveMinutes);
        foreach (var series in new[] { left, a })
        {
            series.SetSegment(At(-257), At(512), 6);
            series.Remove(At(-1));
            series[At(300)] = 9;
        }
        foreach (var series in new[] { right, b })
        {
            series.SetSegment(At(-65), At(513), 3);
            series.Remove(At(256));
        }

        var scaled = TimeSeriesMath.Multiply(left, 2d);
        scaled.Profile.Should().Be(TimeSeriesProfile.Balanced);
        scaled.GetUtcPoints().Should().Equal(TimeSeriesMath.Multiply(a, 2d).GetUtcPoints());
        var intersection = TimeSeriesMath.Divide(left, right);
        intersection.Profile.Should().Be(TimeSeriesProfile.Balanced);
        intersection.GetUtcPoints().Should().Equal(TimeSeriesMath.Divide(a, b).GetUtcPoints());
        var union = TimeSeriesMath.Subtract(right, left, MissingValuePolicy.UnionWithZero);
        union.Profile.Should().Be(TimeSeriesProfile.Balanced);
        union.GetUtcPoints().Should().Equal(TimeSeriesMath.Subtract(b, a, MissingValuePolicy.UnionWithZero).GetUtcPoints());
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(left, right, MissingValuePolicy.Throw));
        TimeSeriesMath.Add(left, left, MissingValuePolicy.Throw).GetUtcPoints().Should().Equal(scaled.GetUtcPoints());

        scaled[At(0)] = 99;
        intersection.Remove(At(0));
        left[At(0)].Should().Be(6);
        right[At(0)].Should().Be(3);
    }

    [Fact]
    public void Division_ShouldIgnoreAbsentDenominatorsButStillRejectExplicitZero()
    {
        var a = TimeSeries<int>.Create(Granularity.FiveMinutes, TimeSeriesProfile.Balanced);
        var b = TimeSeries<int>.Create(Granularity.FiveMinutes, TimeSeriesProfile.Balanced);
        a.SetSegment(At(0), At(64), 12);
        b.SetSegment(At(0), At(64), 2);
        b.Remove(At(32));

        TimeSeriesMath.Divide(a, b).Count.Should().Be(63);
        b[At(32)] = 0;
        b.Optimize();
        Assert.Throws<DivideByZeroException>(() => TimeSeriesMath.Divide(a, b));
    }

    [Fact]
    public void AddingConstantSegments_ShouldEnumerateEveryPointInOrder()
    {
        TimeSeries<double> left = Balanced();
        TimeSeries<double> right = Balanced();
        left.SetSegment(At(-256), At(256), 4);
        right.SetSegment(At(-256), At(256), 3);
        var result = TimeSeriesMath.Add(left, right);

        result.GetUtcPoints().Should().Equal(Enumerable.Range(-256, 512).Select(i => new TimeSeriesPoint<double>(At(i), 7)));
    }

    [Theory]
    [InlineData(Granularity.Hour)]
    [InlineData(Granularity.Week)]
    [InlineData(Granularity.Month)]
    public void Aggregation_ShouldMatchContiguousStorageForGapsAndRepeatedFractionalValues(Granularity target)
    {
        var actual = Balanced();
        var expected = TimeSeries<double>.Create(Granularity.FiveMinutes);
        foreach (var series in new[] { actual, expected })
        {
            series.SetSegment(At(-517), At(-13), 0.1);
            series.SetSegment(At(14), At(1250), 0.3);
            series.Remove(At(255));
            series[At(256)] = -1;
        }
        var sum = TimeSeriesAggregation.Sum(actual, target);
        sum.Profile.Should().Be(TimeSeriesProfile.Balanced);
        sum.GetUtcPoints().Should().Equal(TimeSeriesAggregation.Sum(expected, target).GetUtcPoints());
        TimeSeriesAggregation.Average(actual, target).GetUtcPoints().Should()
            .Equal(TimeSeriesAggregation.Average(expected, target).GetUtcPoints());
        TimeSeriesAggregation.Count(actual, target).GetUtcPoints().Should()
            .Equal(TimeSeriesAggregation.Count(expected, target).GetUtcPoints());
    }

    [Fact]
    public void Resample_ShouldPreserveGapsAndRejectCollisions()
    {
        var series = Balanced();
        series[At(-2)] = 4;
        series[At(13)] = 6;
        var result = TimeSeriesAggregation.Resample(series, Granularity.Hour);
        result.Profile.Should().Be(TimeSeriesProfile.Balanced);
        result.GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<double>(At(-12), 4),
            new TimeSeriesPoint<double>(At(12), 6));
        series[At(15)] = 6;
        Assert.Throws<InvalidOperationException>(() => TimeSeriesAggregation.Resample(series, Granularity.Hour));
    }

    [Fact]
    public void CalendarFloorTo_ShouldFloorSegmentAndPointTimestampsOnUtcGrid()
    {
        var series = TimeSeries<int>.Create(Granularity.Month, new TimeSeriesOptions { Profile = TimeSeriesProfile.Balanced });
        var epoch = DateTimeOffset.UnixEpoch;
        var december = epoch.AddMinutes(-1).ToOffset(TimeSpan.FromHours(2));
        series.SetSegment(december.FloorTo(Granularity.Month), epoch.AddMonths(3).AddDays(2).FloorTo(Granularity.Month), 5);
        series.Optimize();
        series.MinDate.Should().Be(epoch.AddMonths(-1));
        series.MaxDate.Should().Be(epoch.AddMonths(2));
        series[december.FloorTo(Granularity.Month)].Should().Be(5);
        series.Remove(epoch.AddDays(12).FloorTo(Granularity.Month)).Should().BeTrue();
        series[epoch.AddMonths(2).AddDays(3).FloorTo(Granularity.Month)] = 2;
        var result = TimeSeriesAggregation.Sum(series, Granularity.Year);
        result.GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<int>(epoch.AddYears(-1), 5),
            new TimeSeriesPoint<int>(epoch, 7));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(8)]
    public void DictionaryArithmetic_ShouldPreserveGapsAndIndependentWrites(int distinct)
    {
        var a = Balanced();
        var b = Balanced();
        for (int i = 0; i < 128; i++)
        {
            if (i % 13 == 0) continue;
            a[At(i)] = i % distinct;
            b[At(i)] = 1 + (i % distinct) * 2;
        }
        a.Optimize();
        b.Optimize();
        var added = TimeSeriesMath.Add(a, b);
        var scaled = TimeSeriesMath.Divide(added, 2d);
        foreach (var series in new[] { a, b, added, scaled })
            series.GetStatistics().DictionaryBlocks.Should().Be(2);

        for (int i = 0; i < 128; i++)
        {
            var hit = scaled.TryGetValue(At(i), out var value);
            hit.Should().Be(i % 13 != 0);
            if (hit) value.Should().Be((1 + i % distinct * 3) / 2d);
        }
        scaled.SetSegment(At(0), At(64), 100);
        added.Remove(At(63));
        a[At(63)].Should().Be(63 % distinct);
        b[At(63)].Should().Be(1 + 63 % distinct * 2);
    }

    [Fact]
    public void RunArithmetic_ShouldMergeDifferentChangesAndConstantBlocksAcrossPages()
    {
        var left = Balanced();
        var right = Balanced();
        const int length = 3000;
        for (int i = 0; i < length; i++)
        {
            left[At(i - 1200)] = 1 + i / 97;
            right[At(i - 1200)] = 1 + i / 17;
        }
        left.Optimize();
        right.Optimize();
        var output = TimeSeriesMath.Multiply(left, right);
        output.GetStatistics().RunLengthBlocks.Should().BePositive();
        output.GetUtcPoints().Should().Equal(Enumerable.Range(0, length).Select(i =>
            new TimeSeriesPoint<double>(At(i - 1200), (1 + i / 97) * (1 + i / 17))));
    }

    [Fact]
    public void WideAggregation_ShouldSkipUnoccupiedPagesOnBothSidesOfEpoch()
    {
        var source = Balanced();
        source[At(-60000000)] = 10;
        source[At(60000000)] = 20;
        var count = TimeSeriesAggregation.Count(source, Granularity.Hour);
        count.GetStatistics().AllocatedBlocks.Should().Be(32);
        count.GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<int>(At(-60000000), 1),
            new TimeSeriesPoint<int>(At(60000000), 1));
    }

    [Fact]
    public void ArbitraryPrecisionValues_ShouldRoundTripWithoutInspectingStructReferences()
    {
        var a = TimeSeries<System.Numerics.BigInteger>.Create(Granularity.FiveMinutes, TimeSeriesProfile.Balanced);
        var value = System.Numerics.BigInteger.One << 144;
        a.SetSegment(At(-13), At(132), value);
        a.Remove(At(63));
        a.Optimize();
        var result = TimeSeriesMath.Add(a, a);
        result[At(0)].Should().Be(value + value);
        result.TryGetValue(At(63), out _).Should().BeFalse();
        result[At(131)].Should().Be(value + value);
    }

    private struct OrderedDigits : IAggregator<double, long>
    {
        private long _digits;
        public void Reset() => _digits = 0;
        public void Add(double value) => _digits = _digits * 10 + (long)value;
        public long Complete(int count) => _digits * 100 + count;
    }

    [Fact]
    public void CustomAggregates_ShouldSeeAllObservationsInOrderAcrossBlocks()
    {
        var series = Balanced();
        series.SetSegment(At(60), At(72), 2);
        series[At(64)] = 5;
        series.Remove(At(66));
        series.Optimize();
        var result = TimeSeriesAggregation.Aggregate<double, long, OrderedDigits>(series, Granularity.Hour);
        result[At(60)].Should().Be(2222522222211L);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Compaction_ShouldMergeRepeatedArithmeticResultsAndResumeAfterRemovingHighBlock(bool removeSegment)
    {
        var series = Balanced();
        series[At(-1)] = 2;
        series[At(0)] = 1;
        series[At(900)] = 9;
        // The last occupied block disappears but the page containing slot zero survives.
        if (removeSegment)
            series.RemoveSegment(At(900), At(901));
        else
            series.Remove(At(900));
        for (int i = 0; i < 128; i++)
            series[At(i)] = 1 + (i % 2);
        series.GetStatistics().DictionaryBlocks.Should().Be(1);
        series.Optimize();
        var zero = TimeSeriesMath.Subtract(series, series);
        var scaled = TimeSeriesMath.Multiply(series, 0d);
        foreach (var result in new[] { zero, scaled })
        {
            result.Optimize();
            result.GetStatistics().ConstantBlocks.Should().Be(3);
            result.GetUtcPoints().Should().OnlyContain(point => point.Value == 0);
        }
        series[At(1)].Should().Be(2);
    }
}
