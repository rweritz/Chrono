using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class TimeSeriesProfileTest
{
    [Fact]
    public void Factory_ShouldExposeOnlyObservationBoundedAndMetadataTypesAndKeepStorageInternal()
    {
        var type = typeof(TimeSeries<>);
        var seriesTypes = type.Assembly.GetExportedTypes()
            .Where(t => t.IsClass && t.GetInterfaces().Any(i =>
                i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IReadOnlyTimeSeries<>)));
        seriesTypes.Should().BeEquivalentTo(new[] { type, typeof(TimeSeries<,>), typeof(StepwiseTimeSeries<>) });
        typeof(TimeSeries<,>).GetProperty("Item")!.CanWrite.Should().BeFalse();
        type.GetConstructors().Should().BeEmpty();
        typeof(SlotWindow<>).IsVisible.Should().BeFalse();
        typeof(AdaptiveWindow<>).IsVisible.Should().BeFalse();
        typeof(SortedArrayStorage<>).IsVisible.Should().BeFalse();
    }

    [Fact]
    public void FullPageReplacement_ShouldCountExistingPointsOnceAndKeepResultsIndependent()
    {
        static DateTimeOffset At(int slot) => DateTimeOffset.UnixEpoch.AddHours(slot);
        var source = TimeSeries<int>.Create(Granularity.Hour, TimeSeriesProfile.MemoryEfficient);
        source[At(-800)] = 2;
        source[At(-300)] = 5;
        source[At(2050)] = 7;
        source.GetPoints().Should().HaveCount(3);

        source.SetSegment(At(-1024), At(1024), 3);
        source.SetSegment(At(-1024), At(0), 6);
        source.Count.Should().Be(2049);
        source.MinDate.Should().Be(At(-1024));
        source.MaxDate.Should().Be(At(2050));
        var scaled = source * 2;
        var difference = scaled - source;
        source.RemoveSegment(At(-1024), At(1024));
        source.GetPoints().Should().Equal(new TimeSeriesPoint<int>(At(2050), 7));
        scaled[At(0)] = 9;
        scaled[At(-1)].Should().Be(12);
        scaled[At(1)].Should().Be(6);
        difference.GetRuns().Should().Equal(
            new TimeSeriesRun<int>(At(-1024), At(0), 6),
            new TimeSeriesRun<int>(At(0), At(1024), 3),
            new TimeSeriesRun<int>(At(2050), At(2051), 7));
    }

    [Fact]
    public void MemoryEfficient_ShouldCompactUniformPagesAndKeepEditsLocal()
    {
        var start = DateTimeOffset.UnixEpoch;
        var end = start.AddHours(4096);
        var balanced = TimeSeries<int>.Create(Granularity.Hour, TimeSeriesProfile.Balanced);
        var compact = TimeSeries<int>.Create(Granularity.Hour, TimeSeriesProfile.MemoryEfficient);
        foreach (var series in new[] { balanced, compact })
        {
            series.SetSegment(start, end, 2);
            series.Optimize();
        }

        compact.GetStatistics().BufferBytes.Should().BeLessThan(balanced.GetStatistics().BufferBytes);
        compact[start.AddHours(1023)] = 3;
        compact.RemoveSegment(start.AddHours(1024), start.AddHours(2049));
        compact.GetRuns().Should().Equal(
            new TimeSeriesRun<int>(start, start.AddHours(1023), 2),
            new TimeSeriesRun<int>(start.AddHours(1023), start.AddHours(1024), 3),
            new TimeSeriesRun<int>(start.AddHours(2049), end, 2));
        compact.SetSegment(start.AddHours(1023), start.AddHours(2049), 2);
        compact.Optimize();
        compact.GetPoints().Should().Equal(balanced.GetPoints());
        compact.GetStatistics().BufferBytes.Should().BeLessThan(balanced.GetStatistics().BufferBytes);
    }

    public static TheoryData<TimeSeriesProfile, TimeSeriesProfile> ProfilePairs()
    {
        var profiles = Enum.GetValues<TimeSeriesProfile>();
        var pairs = new TheoryData<TimeSeriesProfile, TimeSeriesProfile>();
        foreach (var left in profiles)
        foreach (var right in profiles)
            pairs.Add(left, right);
        return pairs;
    }

    [Theory]
    [MemberData(nameof(ProfilePairs))]
    public void Throw_ShouldSkipSharedGapsButRejectAnUnmatchedZeroInEitherDirection(
        TimeSeriesProfile leftProfile, TimeSeriesProfile rightProfile)
    {
        var start = DateTimeOffset.UnixEpoch;
        var end = start.AddHours(65);
        var left = TimeSeries<int>.Create(Granularity.Hour, leftProfile, capacity: 256);
        var right = TimeSeries<int>.Create(Granularity.Hour, rightProfile, capacity: 256);
        foreach (var series in new[] { left, right })
        {
            series[start.AddHours(1)] = 2;
            series[start] = 0;
            series[end] = 3;
            series.Remove(start.AddHours(1));
        }

        TimeSeriesMath.Add(left, right, MissingValuePolicy.Throw).GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 0), new TimeSeriesPoint<int>(end, 6));
        left[end.AddHours(1)] = 0;
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(left, right, MissingValuePolicy.Throw));
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(right, left, MissingValuePolicy.Throw));
    }

    [Theory]
    [MemberData(nameof(ProfilePairs))]
    public void MixedEditsAndArithmetic_ShouldMatchPointwiseReferenceAcrossProfiles(
        TimeSeriesProfile leftProfile, TimeSeriesProfile rightProfile)
    {
        var left = TimeSeries<int>.Create(Granularity.Hour, leftProfile);
        var right = TimeSeries<int>.Create(Granularity.Hour, rightProfile);
        var a = new SortedDictionary<int, int>();
        var b = new SortedDictionary<int, int>();
        var random = new Random(12701);
        static DateTimeOffset At(int slot) => DateTimeOffset.UnixEpoch.AddHours(slot);

        for (int step = 0; step < 200; step++)
        {
            var (series, reference) = step % 2 == 0 ? (left, a) : (right, b);
            int start = random.Next(-1200, 1200);
            int end = start + random.Next(1, 200);
            int value = random.Next(-3, 4);
            switch (random.Next(5))
            {
                case 0:
                    series.RemoveSegment(At(start), At(end));
                    for (int i = start; i < end; i++)
                        reference.Remove(i);
                    break;
                case 1:
                    series.Remove(At(start)).Should().Be(reference.Remove(start));
                    break;
                case 2:
                    series[At(start)] = reference[start] = value;
                    break;
                default:
                    series.SetSegment(At(start), At(end), value);
                    for (int i = start; i < end; i++)
                        reference[i] = value;
                    break;
            }

            if (step % 25 != 24)
                continue;
            left.Optimize();
            right.Optimize();
            left.Count.Should().Be(a.Count);
            right.Count.Should().Be(b.Count);
            var intersect = (left - right) * 2 + 1;
            intersect.GetPoints().Should().Equal(a.Keys.Intersect(b.Keys).Select(i =>
                new TimeSeriesPoint<int>(At(i), (a[i] - b[i]) * 2 + 1)));

            var union = TimeSeriesMath.Add(left, right, MissingValuePolicy.UnionWithZero);
            var expected = a.Keys.Union(b.Keys).Order().Select(i =>
                new TimeSeriesPoint<int>(At(i), a.GetValueOrDefault(i) + b.GetValueOrDefault(i))).ToArray();
            union.GetPoints().Should().Equal(expected);
            union.Sum(Granularity.Week).GetPoints().Should().Equal(expected
                .GroupBy(p => PeriodGrid.FloorToBucket(p.Timestamp, Granularity.Week))
                .Select(g => new TimeSeriesPoint<int>(g.Key, g.Sum(p => p.Value))));
        }
    }

    [Theory]
    [MemberData(nameof(ProfilePairs))]
    public void BinaryResults_ShouldUseTheMoreMemoryEfficientProfileRegardlessOfOperandOrder(
        TimeSeriesProfile leftProfile, TimeSeriesProfile rightProfile)
    {
        var left = TimeSeries<int>.Create(Granularity.Hour, leftProfile);
        var right = TimeSeries<int>.Create(Granularity.Hour, rightProfile);
        var start = DateTimeOffset.UnixEpoch;
        var expectedProfile = (TimeSeriesProfile)Math.Max((int)leftProfile, (int)rightProfile);

        (left + right).Profile.Should().Be(expectedProfile);
        left.SetSegment(start, start.AddHours(3), 12);
        right.SetSegment(start.AddHours(1), start.AddHours(4), 2);
        foreach (var result in new[] { left + right, left - right, left * right, left / right })
        {
            result.Profile.Should().Be(expectedProfile);
            result.Count.Should().Be(2);
            result.MinDate.Should().Be(start.AddHours(1));
            result.MaxDate.Should().Be(start.AddHours(2));
        }
        var union = TimeSeriesMath.Subtract(left, right, MissingValuePolicy.UnionWithZero);
        union.Profile.Should().Be(expectedProfile);
        union.GetPoints().Select(p => p.Value).Should().Equal(12, 10, 10, -2);
        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(left, right, MissingValuePolicy.Throw));
        left.Profile.Should().Be(leftProfile);
        right.Profile.Should().Be(rightProfile);
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void ScalarAndBucketOperations_ShouldRetainProfileAndUseStrictAlignment(TimeSeriesProfile profile)
    {
        var source = TimeSeries<int>.Create(Granularity.Hour, new TimeSeriesOptions
        {
            Profile = profile,
            AlignMode = AlignMode.Truncate,
            Capacity = 64
        });
        source.Profile.Should().Be(profile);
        source.AlignMode.Should().Be(AlignMode.Truncate);
        var start = DateTimeOffset.UnixEpoch;
        source[start.AddMinutes(40)] = 10;
        source[start.AddDays(2)] = 6;
        foreach (var result in new[]
        {
            source + 1, source - 1, source * 2, source / 2,
            source.Sum(Granularity.Day), source.Average(Granularity.Day), source.Min(Granularity.Day),
            source.Max(Granularity.Day), source.Count(Granularity.Day), source.Resample(Granularity.Day)
        })
        {
            result.Profile.Should().Be(profile);
            result.AlignMode.Should().Be(AlignMode.Strict);
            result.Count.Should().Be(2);
            result.MinDate.Should().Be(start);
            result.MaxDate.Should().Be(start.AddDays(2));
            result.Remove(start);
            source[start].Should().Be(10);
        }

        source.Clear();
        source.Sum(Granularity.Month).Profile.Should().Be(profile);
        source.Sum(Granularity.Month).Count.Should().Be(0);
    }

    [Fact]
    public void Factory_ShouldRejectInvalidProfileAndCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeSeries<int>.Create(Granularity.Day, (TimeSeriesProfile)42));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeSeries<int>.Create(Granularity.Day, capacity: -1));
        Assert.Throws<ArgumentException>(() => TimeSeries<int>.Create(Granularity.NonStandard,
            new TimeSeriesOptions { AlignMode = AlignMode.Truncate }));
        Assert.Throws<ArgumentNullException>(() => TimeSeries<int>.Create(Granularity.Day, null!));
    }
}
