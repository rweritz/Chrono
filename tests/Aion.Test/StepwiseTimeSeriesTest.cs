using FluentAssertions;

namespace Aion.Test;

public class StepwiseTimeSeriesTest
{
    private static readonly DateTimeOffset _start = DateTimeOffset.UnixEpoch;

    [Fact]
    public void LogicalSlots_ShouldIncludeBothEndpoints_AndDistinguishChanges()
    {
        var series = new StepwiseTimeSeries<int>(Granularity.Hour, _start, _start.AddHours(3), 7);
        IReadOnlyStepwiseTimeSeries<int> view = series;
        view.GetChangePoints().Should().Equal(new TimeSeriesPoint<int>(_start, 7), new(_start.AddHours(3), 7));
        view.ChangePointCount.Should().Be(2);
        view.LogicalSlotCount.Should().Be(4);
        view.Count.Should().Be(4);
        view.TryGetValue(_start.AddHours(-1), out var absent).Should().BeFalse();
        absent.Should().Be(0);
        var outside = () => view[_start.AddHours(4)];
        outside.Should().Throw<KeyNotFoundException>();

        series[_start.AddHours(1)] = 0;
        series.Set(_start.AddHours(2), 0);
        view.GetChangePoints().Should().Equal(new TimeSeriesPoint<int>(_start, 7), new(_start.AddHours(1), 0),
            new(_start.AddHours(3), 7));
        series.Select(p => p.Value).Should().Equal(7, 0, 0, 7);
        series.SetSegment(_start, _start.AddHours(3), 7);
        view.ChangePointCount.Should().Be(2);
    }

    [Fact]
    public void Expansion_ShouldBeContiguous_AndClearShouldRetainExpandedRange()
    {
        var series = new StepwiseTimeSeries<int>(Granularity.Hour, _start, _start, 1);
        series.ChangePointCount.Should().Be(1);
        series[_start.AddHours(1)] = 3;
        series.SetSegment(_start.AddHours(-2), _start, 2);
        series.SetSegment(_start.AddHours(2), _start.AddHours(4), 4);
        series.LogicalRangeStart.Should().Be(_start.AddHours(-2));
        series.LogicalRangeEnd.Should().Be(_start.AddHours(3));
        series.GetPoints().Select(p => p.Value).Should().Equal(2, 2, 1, 3, 4, 4);
        var gap = () => series.SetSegment(_start.AddHours(-5), _start.AddHours(-3), 5);
        var gapRight = () => series.Set(_start.AddHours(5), 6);
        gap.Should().Throw<ArgumentOutOfRangeException>();
        gapRight.Should().Throw<ArgumentOutOfRangeException>();
        series.GetPoints().Select(p => p.Value).Should().Equal(2, 2, 1, 3, 4, 4);
        series.Clear();
        series.LogicalSlotCount.Should().Be(6);
        series.GetRuns().Should().Equal(new TimeSeriesRun<int>(_start.AddHours(-2), _start.AddHours(4), 1));
    }

    [Fact]
    public void InvalidRangesAndStrictMisalignment_ShouldFailBeforeMutation()
    {
        var irregular = () => new StepwiseTimeSeries<int>(Granularity.NonStandard, _start, _start, 1);
        var reversed = () => new StepwiseTimeSeries<int>(Granularity.Hour, _start, _start.AddHours(-1), 1);
        var offGrid = () => new StepwiseTimeSeries<int>(Granularity.Hour, _start, _start.AddMinutes(1), 1);
        irregular.Should().Throw<NotSupportedException>();
        reversed.Should().Throw<ArgumentOutOfRangeException>();
        offGrid.Should().Throw<ArgumentException>();
        var series = new StepwiseTimeSeries<int>(Granularity.Hour, _start, _start, 2);
        var invalid = () => series.SetSegment(_start, _start.AddMinutes(59), 4);
        invalid.Should().Throw<ArgumentException>();
        series.GetPoints().Should().Equal(new TimeSeriesPoint<int>(_start, 2));
    }

    [Fact]
    public void FloorTo_ShouldFloorBothBoundsAndWritesBeforeTheEpoch()
    {
        var series = new StepwiseTimeSeries<int>(Granularity.Hour,
            _start.AddMinutes(-1).FloorTo(Granularity.Hour), _start.AddMinutes(1).FloorTo(Granularity.Hour), 3);
        series[_start.AddMinutes(-65).FloorTo(Granularity.Hour)] = 6;
        series.SetSegment(_start.AddMinutes(65).FloorTo(Granularity.Hour), _start.AddMinutes(130).FloorTo(Granularity.Hour), 8);
        series.LogicalRangeStart.Should().Be(_start.AddHours(-2));
        series.LogicalRangeEnd.Should().Be(_start.AddHours(1));
        series.Select(p => p.Value).Should().Equal(6, 3, 3, 8);
        series[_start.AddMinutes(-61).FloorTo(Granularity.Hour)].Should().Be(6);
    }

    [Fact]
    public void LastRepresentableDay_ShouldNotNeedAnExclusiveSuccessor()
    {
        var end = new DateTimeOffset(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);
        var series = new StepwiseTimeSeries<long>(Granularity.Day, end.AddDays(-2), end, 2);
        series.GetRuns().Single().EndExclusive.Should().BeNull();
        series.Sum(Granularity.Year).GetPoints().Single().Value.Should().Be(6);
        series[end] = 4;
        series.GetChangePoints().Last().Should().Be(new TimeSeriesPoint<long>(end, 4));
        series.Clear();
        series[end].Should().Be(2);
    }

    [Fact]
    public void RandomizedSegmentEditsAcrossPages_ShouldKeepCanonicalChangePoints()
    {
        const int length = 4097;
        var random = new Random(122);
        var expected = new int[length];
        var series = new StepwiseTimeSeries<int>(Granularity.QuaterHour, At(0), At(length - 1), 0);
        for (int i = 0; i < 500; i++)
        {
            int start = random.Next(length), end = random.Next(start + 1, length + 1), value = random.Next(4);
            series.SetSegment(At(start), At(end), value);
            Array.Fill(expected, value, start, end - start);
            if (i % 20 == 19)
            {
                var changes = Enumerable.Range(0, length)
                    .Where(j => j == 0 || j == length - 1 || expected[j] != expected[j - 1])
                    .Select(j => new TimeSeriesPoint<int>(At(j), expected[j]));
                series.GetChangePoints().Should().Equal(changes);
                series.Select(point => point.Value).Should().Equal(expected);
            }
        }

        static DateTimeOffset At(int slot) => _start.AddMinutes((slot - 2048) * 15);
    }

    [Fact]
    public void Arithmetic_ShouldPreserveCoverage_AndRejectGappedOrEmptyResults()
    {
        var a = new StepwiseTimeSeries<int>(Granularity.Hour, _start, _start.AddHours(2), 8);
        var b = new StepwiseTimeSeries<int>(Granularity.Hour, _start.AddHours(1), _start.AddHours(3), 2);
        var far = new StepwiseTimeSeries<int>(Granularity.Hour, _start.AddHours(4), _start.AddHours(4), 1);
        (a + b).Select(p => p.Value).Should().Equal(10, 10);
        (a - b).Select(p => p.Value).Should().Equal(6, 6);
        (a * b).Select(p => p.Value).Should().Equal(16, 16);
        (a / b).Select(p => p.Value).Should().Equal(4, 4);
        ((a + 4 - 2) * 3 / 5).Select(p => p.Value).Should().Equal(6, 6, 6);
        var union = TimeSeriesMath.Add(a, b, MissingValuePolicy.UnionWithZero);
        union.Select(p => p.Value).Should().Equal(8, 10, 10, 2);
        var missing = () => TimeSeriesMath.Add(a, b, MissingValuePolicy.Throw);
        var gapped = () => TimeSeriesMath.Subtract(a, far, MissingValuePolicy.UnionWithZero);
        var empty = () => a + far;
        missing.Should().Throw<InvalidOperationException>();
        gapped.Should().Throw<InvalidOperationException>();
        empty.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void MixedArithmetic_ShouldPreserveSparsePresence_AndRequireExplicitSpecialization()
    {
        var bounded = new StepwiseTimeSeries<int>(Granularity.Hour, _start, _start.AddHours(2), 8);
        var sparse = TimeSeries<int>.Create(Granularity.Hour);
        StepwiseTimeSeries<int>.TryCreate(sparse, out _).Should().BeFalse();
        sparse[_start] = 2;
        sparse[_start.AddHours(2)] = 4;
        TimeSeries<int> mixed = sparse - bounded;
        mixed.Select(p => p.Value).Should().Equal(-6, -4);
        (bounded / sparse).Select(p => p.Value).Should().Equal(4, 2);
        StepwiseTimeSeries<int>.TryCreate(mixed, out _).Should().BeFalse();
        var dense = TimeSeriesMath.Add(bounded, sparse, MissingValuePolicy.UnionWithZero);
        StepwiseTimeSeries<int>.TryCreate(dense, out var copy).Should().BeTrue();
        dense.Clear();
        copy!.Select(p => p.Value).Should().Equal(10, 8, 12);
    }

    [Theory]
    [InlineData(3, 28, 23, 92)]
    [InlineData(10, 24, 22, 100)]
    public void Berlin_ShouldAggregateEveryLogicalQuarterHour(int month, int day, int hour, int slots)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var first = new DateTimeOffset(2026, month, day, hour, 0, 0, TimeSpan.Zero);
        var series = new StepwiseTimeSeries<decimal>(Granularity.QuaterHour, first, first.AddMinutes((slots - 1) * 15), 1m);
        series.ChangePointCount.Should().Be(2);
        var plan = series.CreateAggregationPlan(Granularity.Day, zone);
        series.Count(plan)[first].Should().Be(slots);
        series.Sum(Granularity.Day, zone)[first].Should().Be(slots);
        series[first.AddHours(1)] = 5m;
        series.Sum(plan)[first].Should().Be(slots + 4);
        series.Min(plan)[first].Should().Be(1m);
        series.Max(plan)[first].Should().Be(5m);
        series.Average(plan)[first].Should().Be((slots + 4m) / slots);
        series.Aggregate<decimal, decimal, SumOfSquares>(plan)[first].Should().Be(slots + 24);
        var invalid = () => series.Resample(plan);
        invalid.Should().Throw<InvalidOperationException>();
        series[first.AddMinutes(slots * 15)] = 2m;
        var resized = () => series.Sum(plan);
        resized.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void FinerGrid_ShouldRejectNonContiguousResults()
    {
        var series = new StepwiseTimeSeries<int>(Granularity.Hour, _start, _start.AddHours(1), 1);
        var finer = () => series.Resample(Granularity.HalfHour);
        finer.Should().Throw<InvalidOperationException>();
        series.Resample(Granularity.Hour).Select(p => p.Value).Should().Equal(1, 1);
    }

    private struct SumOfSquares : IAggregator<decimal, decimal>
    {
        private decimal _sum;
        public void Reset() => _sum = 0;
        public void Add(decimal value) => _sum += value * value;
        public readonly decimal Complete(int count) => _sum;
    }
}
